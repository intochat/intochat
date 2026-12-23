namespace IntoChat.Signals;

public sealed record CallStarted(string CallId, string? SpaceId, string[] Participants) : Signal;

public sealed record CallAudioSegment(string CallId, string SpeakerId, string AudioCid) : Signal;

public sealed record CallEnded(string CallId, TimeSpan Duration) : Signal;

public sealed record SpeechTranscribed(string CallId, string SpeakerId, string Text, string AudioCid) : Signal;

public sealed record ChatMessagePosted(string ConversationId, string AuthorId, string Text) : Signal;

public sealed record ChatTurnCompleted(string ConversationId, string TurnId, bool Succeeded) : Signal;
