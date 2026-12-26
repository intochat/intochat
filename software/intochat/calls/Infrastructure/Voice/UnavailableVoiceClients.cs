using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal sealed class UnavailableVoiceClients : IVoiceClients
{
    private const string DefaultReason = "No voice provider is configured for this brain.";

    public Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct)
        => Task.FromResult(new Voice<ISpeechToTextClient>(null, null, DefaultReason));

    public Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct)
        => Task.FromResult(new Voice<ITextToSpeechClient>(null, null, DefaultReason));

    public Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct)
        => Task.FromResult(new TalkVoice(null, null, false, 24_000, DefaultReason));
}
