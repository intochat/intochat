using DigitalBrain.Capabilities.Storage;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Storage;

public abstract partial class StorageConformance<TStorage>
{
    [Fact(Timeout = Timeout)]
    public async Task StreamReadRange()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var plan = await Plan(s, ct).ConfigureAwait(false);
        await using (var whole = await s.Storage.OpenRead(plan.Id, null, ct).ConfigureAwait(false))
        {
            Assert.Equal(StorageSeed.PlanBytes.Length, whole.Length);
            Assert.False(string.IsNullOrWhiteSpace(whole.ContentType), "no content type");
            _ = whole.CanSeek;
            Assert.True((await Drain(whole.Content, ct).ConfigureAwait(false)).AsSpan().SequenceEqual(StorageSeed.PlanBytes.Span), "streamed bytes differ");
        }
        await using var range = await s.Storage.OpenRead(plan.Id, new ByteRange(2, 10), ct).ConfigureAwait(false);
        if (range.Length is { } length) { Assert.Equal(10, length); }
        var bytes = await Drain(range.Content, ct).ConfigureAwait(false);
        Assert.Equal(10, bytes.Length);
        Assert.True(bytes.AsSpan().SequenceEqual(StorageSeed.PlanBytes.Span.Slice(2, 10)), "streamed range differs");
    }

    [Fact(Timeout = Timeout)]
    public async Task StreamWriteCommit()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Write, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var name = Unique("stream") + ".bin";
        var bytes = Enumerable.Range(0, 4096).Select(value => (byte)(value % 251)).ToArray();
        await using var write = await s.Storage.OpenWrite(WritePlan.WriteFile(folder, name), ct).ConfigureAwait(false);
        await write.Content.WriteAsync(bytes, ct).ConfigureAwait(false);
        await write.Content.FlushAsync(ct).ConfigureAwait(false);
        Assert.DoesNotContain(await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false), item => item.Name == name);

        var id = await write.Commit(ct).ConfigureAwait(false);
        var stat = await s.Storage.Stat(id, ct).ConfigureAwait(false);
        Assert.Equal(name, stat.Name);
        Assert.Equal(bytes.Length, stat.Size);
        Assert.True((await s.Storage.Read(id, null, ct).ConfigureAwait(false)).Bytes.Span.SequenceEqual(bytes), $"{name} reads back different bytes");
    }

    [Fact(Timeout = Timeout)]
    public async Task StreamWriteAbort()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Write, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);

        var aborted = Unique("aborted") + ".txt";
        await using (var write = await s.Storage.OpenWrite(WritePlan.WriteFile(folder, aborted), ct).ConfigureAwait(false))
        {
            await write.Content.WriteAsync("partial"u8.ToArray(), ct).ConfigureAwait(false);
            await write.Abort(ct).ConfigureAwait(false);
        }

        var disposed = Unique("disposed") + ".txt";
        var handle = await s.Storage.OpenWrite(WritePlan.WriteFile(folder, disposed), ct).ConfigureAwait(false);
        await handle.Content.WriteAsync("partial"u8.ToArray(), ct).ConfigureAwait(false);
        await handle.DisposeAsync().ConfigureAwait(false);

        var names = (await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false)).Select(item => item.Name).ToList();
        Assert.DoesNotContain(aborted, names);
        Assert.DoesNotContain(disposed, names);
    }

    [Fact(Timeout = Timeout)]
    public async Task StreamWriteConflict()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        await Require(s, ItemFlags.Write, ct).ConfigureAwait(false);
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var error = await Assert.ThrowsAnyAsync<StorageException>(async () =>
        {
            await using var write = await s.Storage.OpenWrite(WritePlan.WriteFile(folder, StorageSeed.PlanName), ct).ConfigureAwait(false);
            await write.Content.WriteAsync("overwritten"u8.ToArray(), ct).ConfigureAwait(false);
            _ = await write.Commit(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
        Assert.Equal("conflict", error.Code);
        var plan = await Plan(s, ct).ConfigureAwait(false);
        Assert.True((await s.Storage.Read(plan.Id, null, ct).ConfigureAwait(false)).Bytes.Span.SequenceEqual(StorageSeed.PlanBytes.Span), "Plan.txt was overwritten");
    }

    [Fact(Timeout = Timeout)]
    public async Task StreamWriteUnsupportedWithoutWrite()
    {
        var (s, ct) = await Open().ConfigureAwait(false);
        var flags = (await s.Storage.Describe(ct).ConfigureAwait(false)).Flags;
        Assert.SkipWhen(flags.HasFlag(ItemFlags.Write), $"{typeof(TStorage).Name} offers Write");
        var folder = await SeedFolder(s.Storage, ct).ConfigureAwait(false);
        var name = Unique("readonly") + ".txt";
        var error = await Assert.ThrowsAnyAsync<StorageException>(async () =>
        {
            await using var write = await s.Storage.OpenWrite(WritePlan.WriteFile(folder, name), ct).ConfigureAwait(false);
            await write.Content.WriteAsync("nope"u8.ToArray(), ct).ConfigureAwait(false);
            _ = await write.Commit(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
        Assert.Equal("unsupported", error.Code);
        Assert.DoesNotContain(await All(s.Storage, folder, new ListQuery(), ct).ConfigureAwait(false), item => item.Name == name);
    }
}
