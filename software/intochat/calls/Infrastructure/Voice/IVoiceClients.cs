using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Devices.Voice;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

internal static class VoiceRealtimeMessageTypes
{
    public static readonly RealtimeServerMessageType Interrupted = new("interrupted");
    public static readonly RealtimeServerMessageType ToolEvent = new("tool");
}

internal interface IVoiceClients
{
    Task<Voice<ISpeechToTextClient>> Hear(string brain, CancellationToken ct);
    Task<Voice<ITextToSpeechClient>> Speak(string brain, CancellationToken ct);
    Task<TalkVoice> Talk(string brain, ConversationId conversation, CancellationToken ct);
}

internal sealed record Voice<T>(T? Client, ModelId? Model, string? Unavailable) where T : class;

internal sealed record CascadedVoicePipeline(
    ISpeechToTextClient Hear,
    ITextToSpeechClient Speak,
    IVoiceActivityDetector Vad,
    Func<Func<TalkTool, CancellationToken, Task>, CancellationToken, Task<IChatClient>> OpenChatAsync) : IDisposable
{
    public void Dispose()
    {
        Hear.Dispose();
        Speak.Dispose();
    }
}

internal sealed record TalkVoice(
    IRealtimeClient? Client,
    ModelId? Model,
    bool RecordsItself,
    int InputRate,
    string? Unavailable,
    CascadedVoicePipeline? Cascaded = null)
{
    public bool IsReady => Client is not null || Cascaded is not null;
}
