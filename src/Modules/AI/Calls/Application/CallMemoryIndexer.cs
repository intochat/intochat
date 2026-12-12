using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Application;

/// <summary>
/// Writes one call episode into one brain's own personal memory (Qdrant transcript chunks + the
/// relate graph). It always runs in the brain that will remember the call, never on its behalf.
/// </summary>
internal class CallMemoryIndexer(INeuronProxies brains, ILogger<CallMemoryIndexer> logger)
{
    public virtual async Task IndexAsync(
        BrainId brain,
        string ownerAccount,
        CallRecordDto record,
        CancellationToken ct)
    {
        if (record.Transcript.Length == 0) { return; }

        try
        {
            var memory = brains.Get<IPersonalMemory>(
                new NeuronId(brain, "ai.personal-memory", IPersonalMemory.DefaultKey));

            var humanCount = record.Participants.Length;
            var hasGuests = record.Participants.Any(static p =>
                string.Equals(p.Role, CallRecordParticipantDto.RoleGuest, StringComparison.Ordinal));
            var trust = humanCount <= 1 && !hasGuests
                ? MemoryTrustLevel.OwnerDirect
                : MemoryTrustLevel.SharedParticipant;

            var chunks = record.Transcript
                .Select((line, index) => new MemoryTurnChunkInput(
                    ChunkId: $"{record.CallId}-{index}",
                    SpeakerId: line.SpeakerId,
                    SpeakerName: line.Speaker,
                    IsOwner: string.Equals(line.SpeakerId, ownerAccount, StringComparison.Ordinal)
                        || string.Equals(line.SpeakerId, brain.Value, StringComparison.Ordinal),
                    Text: line.Text,
                    OccurredAt: line.At))
                .ToArray();

            await memory.RecordEpisode(new MemoryEpisodeInput(
                EpisodeId: $"call-{record.CallId}-{brain.Value}",
                ConversationId: record.ConversationId,
                Kind: MemorySourceKind.VoiceVideoCall,
                Trust: trust,
                Title: string.IsNullOrWhiteSpace(record.Summary)
                    ? $"Call · {record.ConversationId}"
                    : record.Summary!,
                StartedAt: record.StartedAt,
                EndedAt: record.EndedAt,
                Participants: [.. record.Participants.Select(static p => p.DisplayName)],
                Chunks: chunks), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(
                ex,
                "Call episode memory indexing failed for brain {BrainId}, call {CallId}.",
                brain.Value,
                record.CallId);
        }
    }
}
