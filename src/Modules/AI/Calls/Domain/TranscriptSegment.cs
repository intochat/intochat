namespace IntoChat.OS.Modules.AI.Calls.Domain;

/// <summary>
/// One spoken segment of a call. Human speech always comes from that person's own track; the
/// assistant's own reply is the other producer. <see cref="SegmentId"/> is stable across an
/// interim and its final so the live rail replaces the line instead of adding one.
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
