namespace IntoChat.OS.Modules.AI.Calls.Domain;

/// <summary>
/// One spoken segment of a call, whichever source produced it: the realtime model's own
/// transcription, a per-track speech-to-text stream, or the assistant's reply. <see cref="SegmentId"/>
/// is stable across an interim and its final so the live rail replaces the line instead of adding one.
/// </summary>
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
    /// <summary>The LiveKit identity the caption is published on behalf of (never null).</summary>
    public string Sender => string.IsNullOrWhiteSpace(SenderIdentity) ? SpeakerId : SenderIdentity;
}
