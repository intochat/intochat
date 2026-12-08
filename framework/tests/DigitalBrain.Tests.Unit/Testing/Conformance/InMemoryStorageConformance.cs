using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Testing.Conformance.Storage;

namespace DigitalBrain.Testing.Tests.Unit.Conformance;

// The reference subject: InMemoryStorage must pass every storage@1 fact (only the read-only stream fact skips).
public sealed class InMemoryStorageConformance : StorageConformance<InMemoryStorage>
{
    internal static readonly IReadOnlyList<ItemId> Hostile =
    [
        new("../outside"),
        new("..\\..\\Windows\\win.ini"),
        new("/etc/passwd"),
        new("C:\\Windows\\System32"),
        new("m:../escape"),
    ];

    protected override Task<StorageSubject> Connect(StorageSeed seed, CancellationToken ct)
    {
        var storage = new InMemoryStorage("Kit memory");
        storage.Seed(seed);
        return Task.FromResult(new StorageSubject(storage, storage.Operations, Hostile));
    }
}

public sealed class FakeStorageSmokeFacts
{
    [Fact]
    public async Task FakeStorage_SeedsDescribesAndReadsQuota()
    {
        var ct = TestContext.Current.CancellationToken;
        var storage = new FakeStorage("Kit fake", Quota.Known(10, 100));
        storage.Seed(StorageSeed.Canonical);
        var desc = await storage.Describe(ct);
        Assert.Equal("Kit fake", desc.Label);
        Assert.Equal(QuotaState.Known, desc.Quota.State);
        Assert.NotEmpty(await storage.Roots(ct));
    }
}
