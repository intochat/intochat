using System.Diagnostics;
using IntoChat.Capabilities.Storage;
using IntoChat.Kernel;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;

namespace IntoChat.Tests.Unit.Storage;

public sealed class StorageParallelAncestorsFacts
{
    [Fact]
    public void IStorageDescribeAndAncestorsAreMarkedReadOnly()
    {
        var describe = typeof(IStorage).GetMethod(nameof(IStorage.Describe));
        var ancestors = typeof(IStorage).GetMethod(nameof(IStorage.Ancestors));

        Assert.NotNull(describe);
        Assert.NotNull(ancestors);
        Assert.True(CallPolicy.IsReadOnly(describe!, implementationMethod: null));
        Assert.True(CallPolicy.IsReadOnly(ancestors!, implementationMethod: null));
    }

    [Fact]
    public async Task ResolveAncestorsBatchAsyncPreservesOrderBoundsConcurrencyAndOutperformsSequential()
    {
        var ct = TestContext.Current.CancellationToken;
        const int itemCount = 16;
        const int maxConcurrency = 8;
        const int perItemDelayMs = 60;

        var storage = new DelayedAncestorsStorage(itemCount, perItemDelayMs);
        var items = Enumerable.Range(0, itemCount)
            .Select(static i => new Item(new ItemId($"item-{i}"), $"file-{i}.txt", ItemKind.File, 10, null, ItemFlags.Read))
            .ToArray();

        var sw = Stopwatch.StartNew();
        var results = await storage.ResolveAncestorsBatchAsync(items, maxConcurrency: maxConcurrency, ct: ct);
        sw.Stop();

        Assert.Equal(itemCount, results.Length);
        for (var i = 0; i < itemCount; i++)
        {
            var chain = results[i];
            var parent = Assert.Single(chain);
            Assert.Equal($"folder-{i}", parent.Id.Value);
        }

        Assert.True(storage.PeakConcurrency > 1, $"Expected concurrent execution, observed peak concurrency {storage.PeakConcurrency}.");
        Assert.True(storage.PeakConcurrency <= maxConcurrency, $"Expected concurrency <= {maxConcurrency}, observed {storage.PeakConcurrency}.");

        // Sequential execution would take at least itemCount * perItemDelayMs = 960ms.
        // With maxConcurrency = 8, 16 items take ~2 batches (~120ms), well below 600ms.
        Assert.True(
            sw.Elapsed < TimeSpan.FromMilliseconds(600),
            $"Expected parallel ancestor batch to complete well under sequential time (960ms), took {sw.ElapsedMilliseconds}ms.");
    }

    [Fact]
    public async Task ResolveAncestorsBatchAsyncFallsBackToEmptyOnStorageExceptionWhenEnabled()
    {
        var ct = TestContext.Current.CancellationToken;
        var storage = new FaultingAncestorsStorage("item-1");
        var items = new[]
        {
            new Item(new ItemId("item-0"), "ok-0.txt", ItemKind.File, 1, null, ItemFlags.Read),
            new Item(new ItemId("item-1"), "bad-1.txt", ItemKind.File, 1, null, ItemFlags.Read),
            new Item(new ItemId("item-2"), "ok-2.txt", ItemKind.File, 1, null, ItemFlags.Read),
        };

        var results = await storage.ResolveAncestorsBatchAsync(items, fallbackOnStorageException: true, ct: ct);

        Assert.Equal(3, results.Length);
        Assert.Equal("parent-item-0", Assert.Single(results[0]).Id.Value);
        Assert.Empty(results[1]);
        Assert.Equal("parent-item-2", Assert.Single(results[2]).Id.Value);
    }

    [Fact]
    public async Task ResolveAncestorsBatchAsyncPropagatesCancellationOnTimeout()
    {
        var storage = new DelayedAncestorsStorage(itemCount: 8, baseDelayMs: 500);
        var items = Enumerable.Range(0, 8)
            .Select(static i => new Item(new ItemId($"item-{i}"), $"file-{i}.txt", ItemKind.File, 10, null, ItemFlags.Read))
            .ToArray();

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(40));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => storage.ResolveAncestorsBatchAsync(items, maxConcurrency: 4, fallbackOnStorageException: true, ct: timeoutCts.Token));
    }

    private sealed class DelayedAncestorsStorage(int itemCount, int baseDelayMs) : IStorage
    {
        private int _active;
        private int _peak;

        public int PeakConcurrency => Volatile.Read(ref _peak);

        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor("Delayed", "test", Quota.Unknown, ItemFlags.Read));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<Item> Stat(ItemId id, CancellationToken ct = default)
            => Task.FromResult(new Item(id, id.Value, ItemKind.File, 0, null, ItemFlags.Read));

        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
            => Task.FromResult(new Content(ReadOnlyMemory<byte>.Empty, "application/octet-stream", 0));

        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public async Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
        {
            var active = Interlocked.Increment(ref _active);
            UpdatePeak(active);
            try
            {
                var idx = int.Parse(id.Value["item-".Length..], System.Globalization.CultureInfo.InvariantCulture);
                // Vary delay slightly so items finish out of order while keeping total delay bounded.
                var jitter = (itemCount - idx) % 4 * 5;
                await Task.Delay(baseDelayMs + jitter, ct);
                return [new Item(new ItemId($"folder-{idx}"), $"Folder {idx}", ItemKind.Folder, null, null, ItemFlags.Read)];
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
            => throw new NotSupportedException();

        private void UpdatePeak(int value)
        {
            int current;
            while ((current = Volatile.Read(ref _peak)) < value)
            {
                if (Interlocked.CompareExchange(ref _peak, value, current) == current)
                {
                    break;
                }
            }
        }
    }

    private sealed class FaultingAncestorsStorage(string failingId) : IStorage
    {
        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor("Faulting", "test", Quota.Unknown, ItemFlags.Read));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<Item> Stat(ItemId id, CancellationToken ct = default)
            => Task.FromResult(new Item(id, id.Value, ItemKind.File, 0, null, ItemFlags.Read));

        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
            => Task.FromResult(new Content(ReadOnlyMemory<byte>.Empty, "application/octet-stream", 0));

        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default)
        {
            if (string.Equals(id.Value, failingId, StringComparison.Ordinal))
            {
                throw new NotFound(id);
            }

            return Task.FromResult<IReadOnlyList<Item>>([
                new Item(new ItemId($"parent-{id.Value}"), $"Parent of {id.Value}", ItemKind.Folder, null, null, ItemFlags.Read),
            ]);
        }

        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
