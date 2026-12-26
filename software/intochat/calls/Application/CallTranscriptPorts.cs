using IntoChat.AI.Calls.Domain;

namespace IntoChat.AI.Calls.Application;

internal interface ICallTranscriptWriter
{
    Task WriteAsync(TranscriptSegment segment, CancellationToken ct);
}
