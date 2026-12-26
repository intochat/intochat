using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Application;

internal sealed partial class CallRecordRecorder(
    CallArchiveGateway archive,
    CallMemoryIndexer memory,
    TimeProvider clock,
    ILogger<CallRecordRecorder> logger,
    CallerAuthority? edge = null)
{
    public async Task<CallRecordDto?> RecordAsync(
        BrainId host, string callId, string conversationId, string media, DateTimeOffset startedAt, DateTimeOffset endedAt,
        CallRecordParticipantDto[] participants, CallTranscriptLine[] transcript, string? summary, string hostAccount, CancellationToken ct)
    {
        if (transcript.Length == 0) { return null; }

        var record = new CallRecordDto(
            callId, host.Value, conversationId, startedAt, endedAt, media, participants, transcript, summary);
        try
        {
            var shares = CallShares.For(record, clock);
            await archive.SaveHostedAsync(host, record, shares, ct).ConfigureAwait(false);
            await memory.IndexAsync(host, hostAccount, record, ct).ConfigureAwait(false);
            await FanOutSharesAsync(host, record, shares, ct).ConfigureAwait(false);
            return record;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRecordFailed(logger, ex, callId, host.Value);
            return null;
        }
    }

    private async Task FanOutSharesAsync(BrainId host, CallRecordDto record, CallShareDto[] shares, CancellationToken ct)
    {
        if (edge is null || shares.Length == 0) { return; }

        foreach (var share in shares)
        {
            if (!BrainId.IsValid(share.ToBrain)) { continue; }
            var participantBrain = new BrainId(share.ToBrain);
            try
            {
                using (edge.Enter(edge.Module("ino", participantBrain)))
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
                LogShareDeliveryDeferred(logger, fanoutEx, share.ToBrain);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Deferred call share delivery for participant brain {ParticipantBrain} (pending pull).")]
    private static partial void LogShareDeliveryDeferred(ILogger logger, Exception error, string participantBrain);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recording call {CallId} in brain {BrainId} failed.")]
    private static partial void LogRecordFailed(ILogger logger, Exception error, string callId, string brainId);
}
