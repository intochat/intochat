using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using LiveKit.Rtc;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal sealed partial class LiveKitTranscriptWriter(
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

        if (segment.IsFinal)
        {
            var line = new CallTranscriptLine(
                segment.SegmentId, segment.SpeakerId, segment.SpeakerName, segment.Text.Trim(), segment.At, IsFinal: true);
            await durable.Append([line], ct).ConfigureAwait(false);
        }

        if (room is not { IsConnected: true } || room.LocalParticipant is not { } local) { return; }

        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SegmentAttribute] = segment.SegmentId,
            [FinalAttribute] = segment.IsFinal ? "true" : "false",
            [SpeakerAttribute] = segment.Sender,
        };
        if (!string.IsNullOrWhiteSpace(segment.TrackSid)) { attributes[TrackAttribute] = segment.TrackSid; }

        try
        {
            await using var writer = await local
                .StreamTextAsync(Topic, attributes, null, Guid.NewGuid().ToString("N"), segment.Sender, null)
                .WaitAsync(ct).ConfigureAwait(false);
            await writer.WriteAsync(segment.Text, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPublishFailed(logger, ex, segment.SegmentId);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "lk.transcription publish failed for segment {SegmentId}.")]
    private static partial void LogPublishFailed(ILogger logger, Exception error, string segmentId);
}
