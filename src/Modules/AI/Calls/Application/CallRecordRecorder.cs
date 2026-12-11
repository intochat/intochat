using DigitalBrain;
using DigitalBrain.Access;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Application;

/// <summary>
/// Records a finished call as one artifact in the host brain, enqueues durable shares for cross-install pulls,
/// and immediately fans out call archive + speaker-attributed personal memories (Qdrant + RelateDB) into every
/// co-hosted participant brain of a 1:1 or group call.
/// </summary>
internal sealed class CallRecordRecorder(
    CallArchiveGateway archive,
    CallMemoryIndexer memory,
    TimeProvider clock,
    ILogger<CallRecordRecorder> logger,
    EdgeAuthority? edge = null)
{
    public async Task<CallRecordDto?> RecordAsync(
        BrainId host,
        string callId,
        string conversationId,
        string media,
        DateTimeOffset startedAt,
        DateTimeOffset endedAt,
        CallRecordParticipantDto[] participants,
        CallTranscriptLine[] transcript,
        string? summary,
        string hostAccount,
        CancellationToken ct)
    {
        if (transcript.Length == 0) { return null; }

        var record = new CallRecordDto(
            CallId: callId,
            HostBrain: host.Value,
            ConversationId: conversationId,
            StartedAt: startedAt,
            EndedAt: endedAt,
            Media: media,
            Participants: participants,
            Transcript: transcript,
            Summary: summary);

        try
        {
            var shares = CallShares.For(record, clock);
            await archive.SaveHostedAsync(host, record, shares, ct).ConfigureAwait(false);
            await memory.IndexAsync(host, hostAccount, record, ct).ConfigureAwait(false);

            // Immediate group-call memory fan-out for co-hosted participant brains (durable share stays as fallback if remote).
            if (edge is not null && shares.Length > 0)
            {
                foreach (var share in shares)
                {
                    if (!BrainId.IsValid(share.ToBrain)) { continue; }
                    var participantBrain = new BrainId(share.ToBrain);
                    try
                    {
                        using (edge.Enter(edge.Module(AIModule.ModuleName, participantBrain)))
                        {
                            if (await archive.ReadLocalAsync(participantBrain, record.CallId, ct).ConfigureAwait(false) is null)
                            {
                                await archive.ImportLocalAsync(participantBrain, record, ct).ConfigureAwait(false);
                                await memory.IndexAsync(participantBrain, share.ToAccount, record, ct).ConfigureAwait(false);
                            }
                            await archive.MarkDeliveredAsync(host, share.ShareId, participantBrain, ct).ConfigureAwait(false);
                        }
                    }
                    catch (Exception fanoutEx) when (fanoutEx is not OperationCanceledException)
                    {
                        logger.LogWarning(fanoutEx, "Deferred call share delivery for participant brain {ParticipantBrain} (pending pull).", share.ToBrain);
                    }
                }
            }

            return record;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Recording call {CallId} in brain {BrainId} failed.", callId, host.Value);
            return null;
        }
    }
}
