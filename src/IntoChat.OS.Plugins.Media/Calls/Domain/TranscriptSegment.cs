namespace IntoChat.OS.Modules.AI.Calls.Domain;

internal sealed record TranscriptSegment(
    string SegmentId,
    string SpeakerId,
    string SpeakerName,
    string Text,
    bool IsFinal,
    DateTimeOffset At,
    string? TrackSid = null,
    string? SenderIdentity = null)
{
    public string Sender => string.IsNullOrWhiteSpace(SenderIdentity) ? SpeakerId : SenderIdentity;
}
