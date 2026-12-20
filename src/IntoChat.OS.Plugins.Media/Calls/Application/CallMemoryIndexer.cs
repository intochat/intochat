using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Memory;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Application;

internal sealed partial class CallMemoryIndexer(INeuronProxies brains, ILogger<CallMemoryIndexer> logger)
{
    public async Task IndexAsync(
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
            await memory.RecordEpisode(BuildEpisode(brain, ownerAccount, record), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogIndexFailed(logger, ex, brain.Value, record.CallId);
        }
    }

    private static MemoryEpisodeInput BuildEpisode(BrainId brain, string ownerAccount, CallRecordDto record)
    {
        var hasGuests = record.Participants.Any(static p =>
            string.Equals(p.Role, CallRecordParticipantDto.RoleGuest, StringComparison.Ordinal));
        var trust = record.Participants.Length <= 1 && !hasGuests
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

        var episodeId = record.Participants.Length > 1 ? $"call-{record.CallId}" : $"call-{record.CallId}-{brain.Value}";
        return new MemoryEpisodeInput(
            EpisodeId: episodeId,
            ConversationId: record.ConversationId,
            Kind: MemorySourceKind.VoiceVideoCall,
            Trust: trust,
            Title: string.IsNullOrWhiteSpace(record.Summary) ? $"Call · {record.ConversationId}" : record.Summary!,
            StartedAt: record.StartedAt,
            EndedAt: record.EndedAt,
            Participants: [.. record.Participants.Select(static p => p.DisplayName)],
            Chunks: chunks);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Call episode memory indexing failed for brain {BrainId}, call {CallId}.")]
    private static partial void LogIndexFailed(ILogger logger, Exception error, string brainId, string callId);
}
