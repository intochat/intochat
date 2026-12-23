using DigitalBrain;

namespace IntoChat.Modules.AI.Calls;

public sealed record CallStarted(
    string CallId,
    string ConversationId,
    string TransportKind) : Signal;

public sealed record SpeechTranscribed(
    string CallId,
    string SpeakerId,
    string SpeakerName,
    string Text,
    DateTimeOffset At) : Signal;

public sealed record CallEnded(
    string CallId,
    string ConversationId,
    TimeSpan Duration,
    int TranscriptLineCount) : Signal;
