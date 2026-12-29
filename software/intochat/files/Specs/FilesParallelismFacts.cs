using System.Diagnostics;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Software.Files.Contracts;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Software.Files.Specs;

public sealed class FilesParallelismFacts
{
    [Fact]
    public async Task ListMountsAsyncDescribesStoragesConcurrentlyAndPreservesOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        var tracker = new ConcurrencyTracker();
        var delays = new[] { 150, 90, 120, 60 };
        var mounts = new DelayedMounts(tracker, delays);

        await using var harness = await SoftwareTestHarness<FilesSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "alice",
            configureFakes: services => services.AddSingleton<IStorageMounts>(mounts),
            ct: ct);

        var explorer = harness.Get<IFilesExplorer>();

        var sw = Stopwatch.StartNew();
        var summaries = await explorer.ListMountsAsync(ct);
        sw.Stop();

        Assert.Equal(delays.Length, summaries.Length);
        for (var i = 0; i < delays.Length; i++)
        {
            Assert.Equal($"mount-{i}", summaries[i].Label);
            Assert.Equal($"alice/mount-{i}/default", summaries[i].ConnectionKey);
            Assert.Equal($"kind-{i}", summaries[i].Kind);
        }

        Assert.True(tracker.Peak > 1, $"Expected concurrent Describe calls, observed peak concurrency {tracker.Peak}.");

        // Sum of delays is 420ms; parallel execution should finish near max(150ms), well under 350ms.
        Assert.True(
            sw.Elapsed < TimeSpan.FromMilliseconds(350),
            $"Expected ListMountsAsync to run in parallel (~150ms) rather than sequentially (420ms), took {sw.ElapsedMilliseconds}ms.");
    }

    private sealed class ConcurrencyTracker
    {
        private int _active;
        private int _peak;

        public int Peak => Volatile.Read(ref _peak);

        public void Enter()
        {
            var active = Interlocked.Increment(ref _active);
            int current;
            while ((current = Volatile.Read(ref _peak)) < active)
            {
                if (Interlocked.CompareExchange(ref _peak, active, current) == current)
                {
                    break;
                }
            }
        }

        public void Exit() => Interlocked.Decrement(ref _active);
    }

    private sealed class DelayedMounts(ConcurrencyTracker tracker, int[] delaysMs) : IStorageMounts
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brainId, CancellationToken ct = default)
        {
            var id = string.IsNullOrEmpty(brainId.Value) ? "alice" : brainId.Value;
            var list = new StorageMount[delaysMs.Length];
            for (var i = 0; i < delaysMs.Length; i++)
            {
                list[i] = new StorageMount(
                    $"{id}/mount-{i}/default",
                    $"mount-{i}",
                    new DelayedDescribeStorage($"Mount {i}", $"kind-{i}", delaysMs[i], tracker));
            }

            return Task.FromResult<IReadOnlyList<StorageMount>>(list);
        }
    }

    private sealed class DelayedDescribeStorage(string label, string kind, int delayMs, ConcurrencyTracker tracker) : IStorage
    {
        public async Task<StorageDescriptor> Describe(CancellationToken ct = default)
        {
            tracker.Enter();
            try
            {
                await Task.Delay(delayMs, ct);
                return new StorageDescriptor(label, kind, Quota.Unknown, ItemFlags.Read | ItemFlags.Search);
            }
            finally
            {
                tracker.Exit();
            }
        }

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Item>>([]);
        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default) => Task.FromResult(new Page<Item>([], null));
        public Task<Item> Stat(ItemId id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => Task.FromResult(new Page<Item>([], null));
        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Item>>([]);
        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
