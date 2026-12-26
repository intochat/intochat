using Orleans;

namespace IntoChat.Software.Calls.Contracts;

[GenerateSerializer]
public sealed record CallStarted(
    [property: Id(0)] string CallId,
    [property: Id(1)] string ConversationId,
    [property: Id(2)] string TransportKind) : Signal;

[GenerateSerializer]
public sealed record SpeechTranscribed(
    [property: Id(0)] string CallId,
    [property: Id(1)] string SpeakerId,
    [property: Id(2)] string SpeakerName,
    [property: Id(3)] string Text,
    [property: Id(4)] DateTimeOffset At) : Signal;

[GenerateSerializer]
public sealed record CallEnded(
    [property: Id(0)] string CallId,
    [property: Id(1)] string ConversationId,
    [property: Id(2)] TimeSpan Duration,
    [property: Id(3)] int TranscriptLineCount) : Signal;
