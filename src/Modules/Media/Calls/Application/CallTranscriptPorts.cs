using IntoChat.Modules.AI.Calls.Domain;

namespace IntoChat.Modules.AI.Calls.Application;

internal interface ICallTranscriptWriter
{
    Task WriteAsync(TranscriptSegment segment, CancellationToken ct);
}
