using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Application;

internal interface ICallTranscriptWriter
{
    Task WriteAsync(TranscriptSegment segment, CancellationToken ct);
}
