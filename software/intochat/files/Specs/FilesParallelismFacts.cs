using IntoChat.Invocation;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Software.Files.Internal;
using Xunit;

namespace IntoChat.Software.Files.Specs;

public sealed class FilesParallelismFacts
{
    [Fact]
    public async Task BrowseDirectoryAsync_Overview_CollectsMountsConcurrentlyAndIsolatesFailures()
    {
        var ct = TestContext.Current.CancellationToken;
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = 0;

        var m1 = new StorageMount("owner/m1/1", "workspace", new BarrierStorage("a.txt", barrier, () =>
        {
            if (Interlocked.Increment(ref entered) == 2) { barrier.TrySetResult(); }
        }), StorageSourceKind.Workspace);
        var m2 = new StorageMount("owner/m2/1", "cloud", new BarrierStorage("b.txt", barrier, () =>
        {
            if (Interlocked.Increment(ref entered) == 2) { barrier.TrySetResult(); }
        }), StorageSourceKind.Cloud);
        var m3 = new StorageMount("owner/m3/1", "broken", new FailingStorage(), StorageSourceKind.GoogleDrive);

        var mounts = new StaticMounts([m1, m2, m3]);
        var result = await FilesCatalogBuilder.BrowseDirectoryAsync(new BrainId("owner"), mounts, localDisk: null, "all", string.Empty, ct);

        Assert.Equal(2, result.Entries.Length);
        Assert.Contains(result.Entries, e => e.Name == "a.txt");
        Assert.Contains(result.Entries, e => e.Name == "b.txt");
    }

    private sealed class StaticMounts(IReadOnlyList<StorageMount> list) : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default) => Task.FromResult(list);
    }

    private sealed class BarrierStorage(string fileName, TaskCompletionSource barrier, Action onEnter) : IStorage
    {
        public Task<StorageDescriptor> Describe(CancellationToken ct = default) => throw new NotImplementedException();
        public async Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
        {
            onEnter();
            await barrier.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
            return [new Item(new ItemId(fileName), fileName, ItemKind.File, 12, null, ItemFlags.Read)];
        }
        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default) => Task.FromResult(new Page<Item>([], null));
        public Task<Item> Stat(ItemId id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class FailingStorage : IStorage
    {
        public Task<StorageDescriptor> Describe(CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<Item> Stat(ItemId id, CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => throw new InvalidOperationException("boom");
        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default) => throw new InvalidOperationException("boom");
    }
}
