using DigitalBrain;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Application;

internal sealed record CallArchiveSyncResult(int Imported);

/// <summary>
/// Pulls call shares a participant brain is addressed by, imports the record into its own archive,
/// writes its own memory episode, then acknowledges the share. Idempotent: a delivered share is gone
/// and an already-imported record is not indexed twice.
/// </summary>
internal sealed class CallArchiveSync(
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
                var pending = await archive.PendingAsync(host, me, ct).ConfigureAwait(false);
                foreach (var share in pending)
                {
                    var record = await archive
                        .ReadSharedAsync(host, share.CallId, me, ct)
                        .ConfigureAwait(false);
                    if (record is null) { continue; }

                    if (await archive.ReadLocalAsync(me, record.CallId, ct).ConfigureAwait(false) is null)
                    {
                        await archive.ImportLocalAsync(me, record, ct).ConfigureAwait(false);
                        await memory.IndexAsync(me, account, record, ct).ConfigureAwait(false);
                    }

                    await archive.MarkDeliveredAsync(host, share.ShareId, me, ct).ConfigureAwait(false);
                    imported++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(
                    ex,
                    "Call archive sync from brain {HostBrain} into {BrainId} failed.",
                    host.Value,
                    me.Value);
            }
        }

        return new CallArchiveSyncResult(imported);
    }
}
