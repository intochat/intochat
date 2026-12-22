namespace IntoChat.Mesh.Domain;

public sealed record CasBlobEntry(string Cid, long SizeBytes, DateTimeOffset LastTouchedUtc);

public sealed record CasGcResult(
    int ScannedCount,
    int DeletedCount,
    long ReclaimedBytes,
    IReadOnlyList<string> DeletedCids);

public sealed class SovereignCasGarbageCollector(
    TimeProvider? clock = null,
    TimeSpan? gracePeriod = null)
{
    public static readonly TimeSpan DefaultGracePeriod = TimeSpan.FromHours(24);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly TimeSpan _gracePeriod = gracePeriod ?? DefaultGracePeriod;

    public CasGcResult SweepOrphans(
        IReadOnlyCollection<string> liveRootCids,
        IReadOnlyList<CasBlobEntry> storedBlobs)
    {
        ArgumentNullException.ThrowIfNull(liveRootCids);
        ArgumentNullException.ThrowIfNull(storedBlobs);
        var live = new HashSet<string>(liveRootCids, StringComparer.OrdinalIgnoreCase);
        var cutoff = _clock.GetUtcNow() - _gracePeriod;
        List<string> deleted = [];
        long reclaimed = 0;

        foreach (var blob in storedBlobs)
        {
            if (live.Contains(blob.Cid) || blob.LastTouchedUtc > cutoff)
            {
                continue;
            }

            deleted.Add(blob.Cid);
            reclaimed += blob.SizeBytes;
        }

        return new CasGcResult(storedBlobs.Count, deleted.Count, reclaimed, deleted);
    }
}
