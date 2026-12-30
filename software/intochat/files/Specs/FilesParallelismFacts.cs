using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Invocation;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Files.Internal;
using IntoChat.Telemetry;
using Orleans.Runtime;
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

    [Fact]
    public async Task BrowseDirectoryAsync_Overview_BoundsMountConcurrencyAndPreservesDeterministicOrder()
    {
        var ct = TestContext.Current.CancellationToken;
        var probe = new ConcurrencyProbe();

        var list = Enumerable.Range(0, 8)
            .Select(i => new StorageMount(
                $"owner/m{i}/1",
                $"workspace-{i}",
                new DelayedMountStorage(
                    $"file-{7 - i:D2}.txt",
                    TimeSpan.FromMilliseconds(35),
                    probe),
                StorageSourceKind.Workspace))
            .ToArray();

        var result = await FilesCatalogBuilder.BrowseDirectoryAsync(
            new BrainId("owner"),
            new StaticMounts(list),
            localDisk: null,
            "all",
            string.Empty,
            ct);

        Assert.True(probe.MaxConcurrent > 1, $"Expected mounts to list concurrently, but maxConcurrent was {probe.MaxConcurrent}.");
        Assert.True(
            probe.MaxConcurrent <= FilesCatalogBuilder.MaxMountConcurrency,
            $"Expected mount concurrency <= {FilesCatalogBuilder.MaxMountConcurrency}, but observed {probe.MaxConcurrent}.");
        Assert.Equal(8, result.Entries.Length);
        Assert.Equal(
            Enumerable.Range(0, 8).Select(i => $"file-{i:D2}.txt").ToArray(),
            result.Entries.Select(static e => e.Name).ToArray());
    }

    [Fact]
    public async Task BrowseDirectoryAsync_Overview_ListsMultipleRootsInParallelWithBoundsAndIsolatesFailures()
    {
        var ct = TestContext.Current.CancellationToken;
        var probe = new ConcurrencyProbe();

        var storage = new MultiRootStorage(
            rootCount: 7,
            failingRootIndex: 2,
            cancellingRootIndex: 5,
            delay: TimeSpan.FromMilliseconds(35),
            probe: probe);

        var mounts = new StaticMounts([
            new StorageMount("owner/gdrive/1", "gdrive", storage, StorageSourceKind.GoogleDrive),
        ]);

        var result = await FilesCatalogBuilder.BrowseDirectoryAsync(
            new BrainId("owner"),
            mounts,
            localDisk: null,
            "all",
            string.Empty,
            ct);

        Assert.True(probe.MaxConcurrent > 1, $"Expected folder roots to list concurrently, but maxConcurrent was {probe.MaxConcurrent}.");
        Assert.True(
            probe.MaxConcurrent <= FilesCatalogBuilder.MaxFolderConcurrency,
            $"Expected folder concurrency <= {FilesCatalogBuilder.MaxFolderConcurrency}, but observed {probe.MaxConcurrent}.");
        Assert.Equal(5, result.Entries.Length);
        Assert.DoesNotContain(result.Entries, static e => e.Name.Contains("root-2", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Entries, static e => e.Name.Contains("root-5", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FilesScreen_HydrateSelectAndContextMenu_ComputesLazyPrefixSha256AndCachesDigest()
    {
        long ioBytes = 0;
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == IntoChatTelemetry.ServiceName && instrument.Name == "intochat.storage.io_bytes")
                {
                    l.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, _, _) => Interlocked.Add(ref ioBytes, measurement));
        listener.Start();

        var localBytesA = Encoding.UTF8.GetBytes("alpha-file-payload");
        var localBytesB = Encoding.UTF8.GetBytes("beta-file-payload");
        var cloudBytesC = Encoding.UTF8.GetBytes("gamma-file-payload");
        var precomputedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("precomputed"))).ToLowerInvariant();

        var localStorage = new TrackingStorage([
            ("a-alpha.txt", localBytesA, null, false),
            ("b-beta.txt", localBytesB, null, false),
            ("d-unreadable.txt", [], null, true),
        ]);
        var cloudStorage = new TrackingStorage([
            ("c-gamma.txt", cloudBytesC, null, false),
            ("e-prehashed.txt", Encoding.UTF8.GetBytes("ignored"), precomputedHash, false),
        ]);

        var mounts = new StaticMounts([
            new StorageMount("owner/local/default", "local", localStorage, StorageSourceKind.LocalPc),
            new StorageMount("owner/cloud/default", "cloud", cloudStorage, StorageSourceKind.Cloud),
        ]);

        var state = new CountingPersistentState<FilesScreenState>();
        var screen = new FilesScreen(state, mounts);

        await screen.On(new FilesOpen());

        // Only the initially selected file ("a-alpha.txt") should be read, with a 64 KiB ByteRange.
        Assert.Equal(1, localStorage.ReadCalls.Count + cloudStorage.ReadCalls.Count);
        var initialRead = Assert.Single(localStorage.ReadCalls);
        Assert.Equal("a-alpha.txt", initialRead.ItemId.Value);
        Assert.Equal(new ByteRange(0, FilesCatalogBuilder.Sha256PrefixBytes), initialRead.Range);
        Assert.True(Interlocked.Read(ref ioBytes) >= localBytesA.Length);

        var expectedAlphaHash = Convert.ToHexString(SHA256.HashData(localBytesA)).ToLowerInvariant();
        var alphaEntry = Assert.Single(screen.Entries, static e => e.Name == "a-alpha.txt");
        Assert.Equal(expectedAlphaHash, alphaEntry.FullSha256);
        Assert.Equal(FilesCatalogBuilder.FormatShortSha256(expectedAlphaHash), alphaEntry.Sha256Short);
        Assert.Contains(FilesCatalogBuilder.FormatShortSha256(expectedAlphaHash), ViewValidation.Serialize(screen.Render()), StringComparison.Ordinal);

        // Unselected unhashed files remain unhashed until selected.
        var betaEntry = Assert.Single(screen.Entries, static e => e.Name == "b-beta.txt");
        Assert.Equal(string.Empty, betaEntry.FullSha256);

        // Refreshing reuses cached digest for the still-selected file without re-reading.
        await screen.On(new FilesRefresh());
        Assert.Equal(1, localStorage.ReadCalls.Count + cloudStorage.ReadCalls.Count);

        // Selecting an unhashed file computes its 64 KiB prefix SHA-256 and caches it.
        await screen.On(new FilesSelectFile(betaEntry.Id));
        Assert.Equal(2, localStorage.ReadCalls.Count);
        Assert.Equal(new ByteRange(0, FilesCatalogBuilder.Sha256PrefixBytes), localStorage.ReadCalls[1].Range);
        var expectedBetaHash = Convert.ToHexString(SHA256.HashData(localBytesB)).ToLowerInvariant();
        var updatedBeta = Assert.Single(screen.Entries, static e => e.Name == "b-beta.txt");
        Assert.Equal(expectedBetaHash, updatedBeta.FullSha256);
        Assert.Equal(FilesCatalogBuilder.FormatShortSha256(expectedBetaHash), updatedBeta.Sha256Short);

        // Re-selecting uses the cache without another Storage.Read.
        await screen.On(new FilesSelectFile(alphaEntry.Id));
        await screen.On(new FilesSelectFile(betaEntry.Id));
        Assert.Equal(2, localStorage.ReadCalls.Count);

        // Opening context menu on an unhashed file computes and caches its digest.
        var gammaEntry = Assert.Single(screen.Entries, static e => e.Name == "c-gamma.txt");
        await screen.On(new FilesOpenContextMenu(gammaEntry.Id));
        Assert.Single(cloudStorage.ReadCalls);
        Assert.Equal(new ByteRange(0, FilesCatalogBuilder.Sha256PrefixBytes), cloudStorage.ReadCalls[0].Range);
        var expectedGammaHash = Convert.ToHexString(SHA256.HashData(cloudBytesC)).ToLowerInvariant();
        var updatedGamma = Assert.Single(screen.Entries, static e => e.Name == "c-gamma.txt");
        Assert.Equal(expectedGammaHash, updatedGamma.FullSha256);

        // Precomputed provider hash does not trigger Storage.Read.
        var prehashedEntry = Assert.Single(screen.Entries, static e => e.Name == "e-prehashed.txt");
        await screen.On(new FilesSelectFile(prehashedEntry.Id));
        Assert.Single(cloudStorage.ReadCalls);
        Assert.Equal(precomputedHash, prehashedEntry.FullSha256);

        // Read failure falls back to deterministic SHA-256 of entry ID.
        var unreadableEntry = Assert.Single(screen.Entries, static e => e.Name == "d-unreadable.txt");
        await screen.On(new FilesSelectFile(unreadableEntry.Id));
        var expectedFallbackHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(unreadableEntry.Id))).ToLowerInvariant();
        var updatedUnreadable = Assert.Single(screen.Entries, static e => e.Name == "d-unreadable.txt");
        Assert.Equal(expectedFallbackHash, updatedUnreadable.FullSha256);
    }

    [Fact]
    public async Task FilesScreen_FilesOpen_PersistsStateAndRendersViewOnce()
    {
        var storage = new TrackingStorage([("report.pdf", Encoding.UTF8.GetBytes("%PDF-1.7"), null, false)]);
        var mounts = new StaticMounts([
            new StorageMount("owner/workspace/default", "workspace", storage, StorageSourceKind.Workspace),
        ]);
        var state = new CountingPersistentState<FilesScreenState>();
        var screen = new FilesScreen(state, mounts);
        var observer = new CountingViewObserver();
        await screen.SubscribeView(observer);

        await screen.On(new FilesOpen(Mount: "workspace", Query: "report", ViewMode: "grid"));

        Assert.Equal(1, state.WriteStateCalls);
        Assert.Equal(1, observer.Notifications);
        Assert.Equal("workspace", state.State.ActiveMountId);
        Assert.Equal("report", state.State.SearchQuery);
        Assert.Equal("grid", state.State.ViewMode);
    }

    private sealed class ConcurrencyProbe
    {
        private int _inFlight;
        private int _maxConcurrent;

        public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);

        public void Enter()
        {
            var candidate = Interlocked.Increment(ref _inFlight);
            int current;
            while (candidate > (current = Volatile.Read(ref _maxConcurrent)))
            {
                if (Interlocked.CompareExchange(ref _maxConcurrent, candidate, current) == current)
                {
                    break;
                }
            }
        }

        public void Exit() => Interlocked.Decrement(ref _inFlight);
    }

    private sealed class CountingPersistentState<TState> : IPersistentState<TState>
        where TState : new()
    {
        public TState State { get; set; } = new();
        public string Etag { get; private set; } = string.Empty;
        public bool RecordExists { get; private set; }
        public int WriteStateCalls { get; private set; }

        public Task ClearStateAsync()
        {
            State = new TState();
            RecordExists = false;
            Etag = string.Empty;
            return Task.CompletedTask;
        }

        public Task ReadStateAsync() => Task.CompletedTask;

        public Task WriteStateAsync()
        {
            WriteStateCalls++;
            RecordExists = true;
            Etag = Guid.NewGuid().ToString("N");
            return Task.CompletedTask;
        }
    }

    private sealed class CountingViewObserver : IScreenViewObserver
    {
        public int Notifications { get; private set; }

        public Task OnViewChanged(PublishedView view)
        {
            Notifications++;
            return Task.CompletedTask;
        }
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

    private sealed class DelayedMountStorage(string fileName, TimeSpan delay, ConcurrencyProbe probe) : IStorage
    {
        public Task<StorageDescriptor> Describe(CancellationToken ct = default) => throw new NotImplementedException();
        public async Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
        {
            probe.Enter();
            try
            {
                await Task.Delay(delay, ct);
                return [new Item(new ItemId(fileName), fileName, ItemKind.File, 12, null, ItemFlags.Read)];
            }
            finally
            {
                probe.Exit();
            }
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

    private sealed class MultiRootStorage(
        int rootCount,
        int failingRootIndex,
        int cancellingRootIndex,
        TimeSpan delay,
        ConcurrencyProbe probe) : IStorage
    {
        public Task<StorageDescriptor> Describe(CancellationToken ct = default) => throw new NotImplementedException();

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
        {
            IReadOnlyList<Item> roots = Enumerable.Range(0, rootCount)
                .Select(i => new Item(new ItemId($"root-{i}"), $"Root {i}", ItemKind.Folder, 0, null, ItemFlags.Read))
                .ToArray();
            return Task.FromResult(roots);
        }

        public async Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
        {
            probe.Enter();
            try
            {
                await Task.Delay(delay, ct);
                if (folder.Value == $"root-{failingRootIndex}")
                {
                    throw new InvalidOperationException("root failure");
                }
                if (folder.Value == $"root-{cancellingRootIndex}")
                {
                    throw new OperationCanceledException("provider timeout");
                }

                return new Page<Item>(
                    [new Item(new ItemId($"{folder.Value}/item.txt"), $"{folder.Value}-item.txt", ItemKind.File, 16, null, ItemFlags.Read)],
                    null);
            }
            finally
            {
                probe.Exit();
            }
        }

        public Task<Item> Stat(ItemId id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class TrackingStorage(IReadOnlyList<(string Name, byte[] Bytes, string? Hash, bool FailRead)> files) : IStorage
    {
        public ConcurrentQueue<(ItemId ItemId, ByteRange? Range)> ReadCallsQueue { get; } = new();
        public List<(ItemId ItemId, ByteRange? Range)> ReadCalls => [.. ReadCallsQueue];

        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor("Tracking", "tracking", Quota.Unknown, ItemFlags.Read));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
        {
            var items = files
                .Select(f => new Item(new ItemId(f.Name), f.Name, ItemKind.File, f.Bytes.LongLength, null, ItemFlags.Read, Hash: f.Hash))
                .ToArray();
            return Task.FromResult(new Page<Item>(items, null));
        }

        public Task<Item> Stat(ItemId id, CancellationToken ct = default) => throw new NotImplementedException();

        public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default)
        {
            ReadCallsQueue.Enqueue((id, range));
            var file = files.First(f => string.Equals(f.Name, id.Value, StringComparison.OrdinalIgnoreCase));
            if (file.FailRead)
            {
                throw new IOException("simulated read error");
            }

            return Task.FromResult(new Content(file.Bytes, "application/octet-stream", file.Bytes.LongLength));
        }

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
