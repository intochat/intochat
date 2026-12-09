using DigitalBrain;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Application;

/// <summary>
/// Records a finished call as one artifact in the host brain and enqueues a share for every
/// registered participant. The host's own memory episode is written here; participants index theirs
/// when they pull the share.
/// </summary>
internal sealed class CallRecordRecorder(
    CallArchiveGateway archive,
    CallMemoryIndexer memory,
    TimeProvider clock,
    ILogger<CallRecordRecorder> logger)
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
            await archive.SaveHostedAsync(host, record, CallShares.For(record, clock), ct).ConfigureAwait(false);
            await memory.IndexAsync(host, hostAccount, record, ct).ConfigureAwait(false);
            return record;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Recording call {CallId} in brain {BrainId} failed.", callId, host.Value);
            return null;
        }
    }
}
