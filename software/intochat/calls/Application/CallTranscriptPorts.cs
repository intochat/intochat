using IntoChat.Software.Calls.Domain;

namespace IntoChat.Software.Calls.Application;

internal interface ICallTranscriptWriter
{
    Task WriteAsync(TranscriptSegment segment, CancellationToken ct);
}
