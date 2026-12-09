using LiveKit.Rtc;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>
/// Publishes live captions on LiveKit's official <c>lk.transcription</c> text stream. The kernel scribe
/// is one participant, so the speaker is carried in the <c>intoChat.speaker</c> attribute (and the official
/// <c>lk.transcribed_track_id</c>) instead of the stream sender's identity.
/// </summary>
internal sealed class TranscriptStream(ILogger logger)
{
    public const string Topic = "lk.transcription";
    public const string SpeakerAttribute = "intoChat.speaker";
    public const string TrackAttribute = "lk.transcribed_track_id";
    public const string SegmentAttribute = "lk.segment_id";
    public const string FinalAttribute = "lk.transcription_final";

    public async Task PublishAsync(Room room, CallTranscriptLine line, string? trackSid, CancellationToken ct)
    {
        if (room.LocalParticipant is not { } local) { return; }

        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SegmentAttribute] = line.TurnId,
            [FinalAttribute] = line.IsFinal ? "true" : "false",
            [SpeakerAttribute] = line.SpeakerId,
        };
        if (!string.IsNullOrWhiteSpace(trackSid)) { attributes[TrackAttribute] = trackSid; }

        try
        {
            await local.SendTextAsync(line.Text, Topic, attributes, [], line.TurnId).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "lk.transcription publish failed for turn {TurnId}.", line.TurnId);
        }
    }
}
