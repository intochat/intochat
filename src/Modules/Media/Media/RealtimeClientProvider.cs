using System.ClientModel;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OpenAI.Realtime;

namespace IntoChat.OS.Modules.AI.Media;

internal sealed class RealtimeClientProvider(
    IHttpClientFactory? httpClientFactory = null,
    ILoggerFactory? loggerFactory = null) : IRealtimeClientProvider
{
    public IRealtimeClient CreateRealtimeClient(RealtimeEndpointSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Provider == AiProvider.Google)
        {
            return new GeminiLiveRealtimeClient(
                spec.ModelId,
                spec.Credential,
                endpoint: spec.Endpoint,
                logger: loggerFactory?.CreateLogger<GeminiLiveRealtimeSession>());
        }

        if (spec.Provider is AiProvider.OpenAI or AiProvider.AzureFoundry)
        {
            var sessionLogger = loggerFactory?.CreateLogger<NativeOpenAiRealtimeSession>();
            if (spec.Endpoint is { } endpoint)
            {
                var rawClient = new RealtimeClient(
                    new ApiKeyCredential(spec.Credential),
                    new RealtimeClientOptions { Endpoint = endpoint });
                return new NativeOpenAiRealtimeClient(rawClient, spec.ModelId, sessionLogger);
            }

            return new NativeOpenAiRealtimeClient(spec.Credential, spec.ModelId, sessionLogger);
        }

        throw new NotSupportedException($"Provider '{spec.Provider}' does not support realtime voice.");
    }

    public ISpeechToTextClient? CreateGoogleSpeechToText(string modelId, string apiKey)
        => httpClientFactory is not null
            ? new GeminiSpeechToTextClient(modelId, apiKey, httpClientFactory)
            : throw new InvalidOperationException("IHttpClientFactory is required for GeminiSpeechToTextClient.");

    public ITextToSpeechClient? CreateGoogleTextToSpeech(string modelId, string apiKey)
        => httpClientFactory is not null
            ? new GeminiTextToSpeechClient(modelId, apiKey, httpClientFactory)
            : throw new InvalidOperationException("IHttpClientFactory is required for GeminiTextToSpeechClient.");
}

internal sealed class VoicePcmAudioDecoder : IPcmAudioDecoder
{
    public byte[] DecodeToMonoPcm16(DataContent data, int targetSampleRate)
        => VoiceAudioDecoder.DecodeToMonoPcm16(data, targetSampleRate);
}
