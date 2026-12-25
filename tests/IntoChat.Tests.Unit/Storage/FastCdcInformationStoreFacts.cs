using IntoChat.Capabilities.Cas;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.Tests.Unit.Storage;

public sealed class FastCdcInformationStoreFacts
{
    [Fact]
    public async Task MiddleInsertPreservesMoreThan75PercentChunks()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryFastCdcInformationStore(new FakeTimeProvider(new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero)));
        var original = CreateDeterministicBytes(256 * 1024, seed: 42);
        var first = await store.PutAsync(original, "application/octet-stream", ct);

        var inserted = CreateDeterministicBytes(37, seed: 99);
        var midpoint = original.Length / 2;
        var modified = new byte[original.Length + inserted.Length];
        Buffer.BlockCopy(original, 0, modified, 0, midpoint);
        Buffer.BlockCopy(inserted, 0, modified, midpoint, inserted.Length);
        Buffer.BlockCopy(original, midpoint, modified, midpoint + inserted.Length, original.Length - midpoint);

        var second = await store.PutAsync(modified, "application/octet-stream", ct);
        var reuseRatio = (double)second.ReusedChunks / second.TotalChunks;

        Assert.True(first.TotalChunks >= 16);
        Assert.True(reuseRatio > 0.75, $"Expected >75% chunk reuse on middle insert, got {reuseRatio:P2} ({second.ReusedChunks}/{second.TotalChunks}).");
        Assert.Equal(modified, await store.ReadAllAsync(second.Manifest.RootCid, ct));
    }

    [Fact]
    public async Task MerkleRootCidIsDeterministicAcrossTimestamps()
    {
        var ct = TestContext.Current.CancellationToken;
        var payload = CreateDeterministicBytes(64 * 1024, seed: 7);
        var firstStore = new InMemoryFastCdcInformationStore(new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        var secondStore = new InMemoryFastCdcInformationStore(new FakeTimeProvider(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero)));

        var first = await firstStore.PutAsync(payload, ct: ct);
        var second = await secondStore.PutAsync(payload, ct: ct);
        var mutated = (byte[])payload.Clone();
        mutated[^1] ^= 0xFF;
        var third = await secondStore.PutAsync(mutated, ct: ct);

        Assert.Equal(first.Manifest.RootCid, second.Manifest.RootCid);
        Assert.NotEqual(first.Manifest.RootCid, third.Manifest.RootCid);
    }

    [Fact]
    public async Task ReadRangeAsyncHydratesOnlyOverlappingChunks()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"intochat-cas-lazy-{Guid.NewGuid():N}");
        try
        {
            var store = new FileSystemFastCdcInformationStore(root, new FakeTimeProvider(new DateTimeOffset(2026, 4, 1, 12, 0, 0, TimeSpan.Zero)));
            var payload = CreateDeterministicBytes(96 * 1024, seed: 13);
            var put = await store.PutAsync(payload, ct: ct);
            Assert.True(put.Manifest.Chunks.Length >= 3);

            var firstChunk = put.Manifest.Chunks[0];
            var firstChunkPath = Path.Combine(root, "chunks", firstChunk.Cid.Value[..2], $"{firstChunk.Cid.Value}.bin");
            File.Delete(firstChunkPath);
            Assert.False(await store.HasChunkAsync(firstChunk.Cid, ct));

            var targetChunk = put.Manifest.Chunks[^1];
            var slice = await store.ReadRangeAsync(put.Manifest.RootCid, targetChunk.Offset + 10, targetChunk.Length - 10, ct);

            Assert.NotNull(slice);
            Assert.Equal(payload.AsSpan((int)targetChunk.Offset + 10, targetChunk.Length - 10).ToArray(), slice);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task FileSystemStoreRoundTripsManifestAndPayload()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), $"intochat-cas-rt-{Guid.NewGuid():N}");
        var createdAt = new DateTimeOffset(2026, 4, 2, 8, 30, 0, TimeSpan.Zero);
        try
        {
            var store = new FileSystemFastCdcInformationStore(root, new FakeTimeProvider(createdAt));
            var payload = CreateDeterministicBytes(48 * 1024, seed: 21);

            var put = await store.PutAsync(payload, "application/x-intochat-test", ct);
            var manifest = await store.GetManifestAsync(put.Manifest.RootCid, ct);
            var roundTripped = await store.ReadAllAsync(put.Manifest.RootCid, ct);
            var range = await store.ReadRangeAsync(put.Manifest.RootCid, 1000, 4096, ct);

            Assert.NotNull(manifest);
            Assert.Equal(put.Manifest.RootCid, manifest.RootCid);
            Assert.Equal(payload.Length, manifest.TotalBytes);
            Assert.Equal("application/x-intochat-test", manifest.ContentType);
            Assert.Equal(createdAt, manifest.CreatedAtUtc);
            foreach (var chunk in manifest.Chunks)
            {
                Assert.True(await store.HasChunkAsync(chunk.Cid, ct));
            }
            Assert.Equal(payload, roundTripped);
            Assert.Equal(payload.AsSpan(1000, 4096).ToArray(), range);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static byte[] CreateDeterministicBytes(int length, int seed)
    {
        var buffer = new byte[length];
        new Random(seed).NextBytes(buffer);
        return buffer;
    }
}
