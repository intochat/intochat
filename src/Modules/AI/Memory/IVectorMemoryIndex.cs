using DigitalBrain;
using IntoChat.OS.Contracts.Decisions;

namespace IntoChat.OS.Modules.AI.Memory;

internal interface IVectorMemoryIndex
{
    const string EpisodicSummariesCollection = "brain_episodic_summaries";
    const string TranscriptChunksCollection = "brain_transcript_chunks";

    Task UpsertAsync(string brainId, string collection, VectorMemoryDocument document, CancellationToken ct = default);

    async Task UpsertBatchAsync(BrainId brain, string collection, IReadOnlyList<VectorMemoryDocument> documents, CancellationToken ct = default)
    {
        foreach (var document in documents)
        {
            await UpsertAsync(brain.Value, collection, document, ct).ConfigureAwait(false);
        }
    }

    Task<PersonalMemoryHit[]> SearchAsync(string brainId, PersonalMemorySearchRequest request, CancellationToken ct = default);

    Task DeleteByMemoryIdAsync(string brainId, string memoryId, CancellationToken ct = default) => Task.CompletedTask;
}

internal sealed record VectorMemoryDocument(
    string Id, string Kind, string Title, string Text, DateTimeOffset? OccurredAt, float[]? DenseVector = null,
    string? RecordingFileId = null, string? MeetingEventRef = null, string[]? Participants = null,
    string? Project = null, string? Language = null, string? ConversationId = null,
    string? Speaker = null, string? Trust = null, string? MemoryId = null, VectorTag? Tag = null);

internal sealed record PersistedVectorRecord(string BrainId, string Collection, VectorMemoryDocument Document);
