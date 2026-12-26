using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal sealed class SdkVoiceClients(
    ISpeechToTextClient? stt = null,
    ITextToSpeechClient? tts = null) : IVoiceClients
{
    public Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
        => Task.FromResult(stt is not null
            ? new Voice<ISpeechToTextClient>(stt, new ModelId("sdk"), null)
            : new Voice<ISpeechToTextClient>(null, null, "No speech-to-text provider is configured for this brain."));

    public Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
        => Task.FromResult(tts is not null
            ? new Voice<ITextToSpeechClient>(tts, new ModelId("sdk"), null)
            : new Voice<ITextToSpeechClient>(null, null, "No text-to-speech provider is configured for this brain."));

    public Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
        => Task.FromResult(new TalkVoice(null, null, false, 24_000, "No realtime duplex voice provider is configured for this brain."));
}
