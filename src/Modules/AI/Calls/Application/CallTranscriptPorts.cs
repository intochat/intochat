using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Application;

/// <summary>
/// The one writer of call transcript segments. A segment is appended to the durable transcript when
/// it is final and published on the official LiveKit <c>lk.transcription</c> text stream, so every
/// source (provider, scribe, assistant reply) reaches the participants through one path.
/// </summary>
internal interface ICallTranscriptWriter
{
    Task WriteAsync(TranscriptSegment segment, CancellationToken ct);
}
