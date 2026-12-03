using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI;

/// <summary>
/// Unified personal memory neuron (<c>ai.personal-memory</c>) providing voice-optimized
/// bilingual hybrid search, collaborator briefs, and recording reads.
/// </summary>
[Neuron("ai.personal-memory")]
internal sealed class PersonalMemoryNeuron(IVectorMemoryIndex? index = null) : DigitalBrain.Neurons.Neuron, IPersonalMemory
{
    private readonly IVectorMemoryIndex _index = index ?? new LocalHybridVectorMemoryIndex();

    public Task<PersonalMemoryHit[]> Search(PersonalMemorySearchRequest request, CancellationToken ct = default)
        => _index.SearchAsync(Id.Brain.Value, request, ct);

    public async Task<PersonBriefResult?> PersonBrief(string nameOrEmail, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(nameOrEmail)) { return null; }
        var hits = await _index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(
            Query: string.Empty,
            Person: nameOrEmail.Trim().TrimStart('@'),
            Limit: 10), ct).ConfigureAwait(true);

        if (hits.Length == 0) { return null; }

        return new PersonBriefResult(
            Name: nameOrEmail.Trim(),
            Email: nameOrEmail.Contains('@') && nameOrEmail.Contains('.') ? nameOrEmail.Trim() : null,
            Organization: null,
            SharedMeetingCount: hits.Length,
            RecentMeetings: [.. hits.Take(5).Select(static h => h.Title)],
            OpenCommitments: []);
    }

    public async Task<RecordingReadResult?> ReadRecording(string fileId, int? chapterIndex = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fileId)) { return null; }
        var hits = await _index.SearchAsync(Id.Brain.Value, new PersonalMemorySearchRequest(
            Query: fileId,
            Limit: 5), ct).ConfigureAwait(true);
        var match = hits.FirstOrDefault(h => string.Equals(h.RecordingFileId, fileId, StringComparison.OrdinalIgnoreCase)) ?? hits.FirstOrDefault();
        if (match is null) { return null; }

        return new RecordingReadResult(
            FileId: fileId,
            Title: match.Title,
            Summary: match.Snippet,
            Decisions: [],
            ActionItems: []);
    }
}
