using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using LiveKit.Rtc;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

/// <summary>
/// The single writer of call transcripts. Finals are appended to the durable transcript and every
/// segment is published on LiveKit's official <c>lk.transcription</c> text stream, with the speaker
/// carried by the official attributes and by the stream sender identity.
/// </summary>
internal sealed class LiveKitTranscriptWriter(
    ICallTranscript durable,
    Room? room,
    ILogger logger) : ICallTranscriptWriter
{
    internal const string Topic = "lk.transcription";
    internal const string SegmentAttribute = "lk.segment_id";
    internal const string FinalAttribute = "lk.transcription_final";
    internal const string TrackAttribute = "lk.transcribed_track_id";
    internal const string SpeakerAttribute = "intoChat.speaker";

    public async Task WriteAsync(TranscriptSegment segment, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(segment.Text)) { return; }

        // The durable transcript keeps final lines only; interims live on the rail for the time it
        // takes the speaker (or the model) to finish the same segment.
        if (segment.IsFinal)
        {
            var line = new CallTranscriptLine(
                segment.SegmentId,
                segment.SpeakerId,
                segment.SpeakerName,
                segment.Text.Trim(),
                segment.At,
                IsFinal: true);
            await durable.Append([line], ct).ConfigureAwait(false);
        }

        if (room is not { IsConnected: true } || room.LocalParticipant is not { } local) { return; }

        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SegmentAttribute] = segment.SegmentId,
            [FinalAttribute] = segment.IsFinal ? "true" : "false",
            [SpeakerAttribute] = segment.Sender,
        };
        if (!string.IsNullOrWhiteSpace(segment.TrackSid))
        {
            attributes[TrackAttribute] = segment.TrackSid;
        }

        try
        {
            // One stream per update: the stream id is unique, the segment id is stable across the
            // interim and its final, and the sender is the person the caption belongs to. The server
            // honours the sender override for an agent participant; a dev server falls back to the
            // local participant, and the speaker attribute keeps the label correct either way.
            await using var writer = await local
                .StreamTextAsync(
                    topic: Topic,
                    attributes: attributes,
                    destinationIdentities: null,
                    streamId: Guid.NewGuid().ToString("N"),
                    senderIdentity: segment.Sender,
                    totalSize: null)
                .WaitAsync(ct)
                .ConfigureAwait(false);
            await writer.WriteAsync(segment.Text, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "lk.transcription publish failed for segment {SegmentId}.", segment.SegmentId);
        }
    }
}
