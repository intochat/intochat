using DigitalBrain;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Application;

internal sealed record CallArchiveSyncResult(int Imported);

internal sealed partial class CallArchiveSync(
    CallArchiveGateway archive,
    CallMemoryIndexer memory,
    ILogger<CallArchiveSync> logger)
{
    public async Task<CallArchiveSyncResult> SyncAsync(
        BrainId me,
        string account,
        IReadOnlyList<BrainId> hosts,
        CancellationToken ct)
    {
        var imported = 0;
        foreach (var host in hosts.Where(host => host != me).Distinct())
        {
            try
            {
                imported += await SyncHostSharesAsync(host, me, account, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSyncFailed(logger, ex, host.Value, me.Value);
            }
        }

        return new CallArchiveSyncResult(imported);
    }

    private async Task<int> SyncHostSharesAsync(BrainId host, BrainId me, string account, CancellationToken ct)
    {
        var imported = 0;
        var pending = await archive.PendingAsync(host, me, ct).ConfigureAwait(false);
        foreach (var share in pending)
        {
            var record = await archive.ReadSharedAsync(host, share.CallId, me, ct).ConfigureAwait(false);
            if (record is null) { continue; }

            if (await archive.ReadLocalAsync(me, record.CallId, ct).ConfigureAwait(false) is null)
            {
                await archive.ImportLocalAsync(me, record, ct).ConfigureAwait(false);
                await memory.IndexAsync(me, account, record, ct).ConfigureAwait(false);
            }

            await archive.MarkDeliveredAsync(host, share.ShareId, me, ct).ConfigureAwait(false);
            imported++;
        }

        return imported;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Call archive sync from brain {HostBrain} into {BrainId} failed.")]
    private static partial void LogSyncFailed(ILogger logger, Exception error, string hostBrain, string brainId);
}
