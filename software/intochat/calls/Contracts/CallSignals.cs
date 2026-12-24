namespace IntoChat.Modules.AI.Calls;

[Immutable]
public sealed record CallStarted(
    string CallId,
    string ConversationId,
    string TransportKind) : Signal;

[Immutable]
public sealed record SpeechTranscribed(
    string CallId,
    string SpeakerId,
    string SpeakerName,
    string Text,
    DateTimeOffset At) : Signal;

[Immutable]
public sealed record CallEnded(
    string CallId,
    string ConversationId,
    TimeSpan Duration,
    int TranscriptLineCount) : Signal;
