using DigitalBrain.Capabilities.Storage;
using IntoChat.OS.Modules.LocalDisk;

namespace IntoChat.OS.Modules.Microsoft.Windows.Tests.Unit;

// D-11, CAP-04: a Windows PC's quota sums the distinct volumes of its allowed roots, used = TotalSize - AvailableFreeSpace; anything
// uncertain is Unknown, never 0 and never an exception.
public sealed class LocalQuotaFacts
{
    [Fact]
    public void VolumeQuotaSummingDeduplicationAndUnknownFallbacks()
    {
        var single = LocalVolumes.QuotaFor([@"C:\data"], new FakeVolumeSource(new() { [@"C:\"] = Row(@"C:\", true, 100, 40) }));
        Assert.Equal((QuotaState.Known, 60L, 100L), (single.State, single.Used, single.Total));

        var dedup = LocalVolumes.QuotaFor([@"C:\a", @"c:\b"], new FakeVolumeSource(new() { [@"C:\"] = Row(@"C:\", true, 100, 40) }));
        Assert.Equal((60L, 100L), (dedup.Used!.Value, dedup.Total!.Value));

        var summed = LocalVolumes.QuotaFor([@"C:\a", @"D:\b"], new FakeVolumeSource(new() { [@"C:\"] = Row(@"C:\", true, 100, 40), [@"D:\"] = Row(@"D:\", true, 50, 10) }));
        Assert.Equal((QuotaState.Known, 100L, 150L), (summed.State, summed.Used, summed.Total));

        foreach (Exception error in new Exception[] { new IOException("device"), new UnauthorizedAccessException("no"), new DriveNotFoundException("gone") })
        {
            Assert.Equal(QuotaState.Unknown, LocalVolumes.QuotaFor([@"C:\a"], new FakeVolumeSource([], error)).State);
        }

        foreach (var (ready, total, free) in new[] { (false, 100L, 40L), (true, 0L, 0L), (true, -1L, 0L) })
        {
            var quota = LocalVolumes.QuotaFor([@"C:\a", @"D:\b"], new FakeVolumeSource(new() { [@"C:\"] = Row(@"C:\", true, 100, 40), [@"D:\"] = Row(@"D:\", ready, total, free) }));
            Assert.Equal(QuotaState.Unknown, quota.State);
            Assert.Null(quota.Total);
        }

        Assert.Equal(QuotaState.Unknown, LocalVolumes.QuotaFor([], new FakeVolumeSource([])).State);
    }

    private static VolumeRow Row(string name, bool ready, long total, long free)
        => new(name, "NTFS", ready, DriveType.Fixed, free, total);

    private sealed class FakeVolumeSource(Dictionary<string, VolumeRow> volumes, Exception? failure = null) : IVolumeSource
    {
        public IReadOnlyList<VolumeRow> Drives() => [.. volumes.Values];

        public VolumeRow? ForPath(string path)
        {
            if (failure is not null) { throw failure; }
            var volumeRoot = path.Length >= 2 && path[1] == ':' ? char.ToUpperInvariant(path[0]) + @":\" : null;
            return volumeRoot is null ? null : volumes.FirstOrDefault(pair => string.Equals(pair.Key, volumeRoot, StringComparison.OrdinalIgnoreCase)).Value;
        }
    }
}
