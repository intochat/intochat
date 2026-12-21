using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using DigitalBrain.Testing;

namespace DigitalBrain.Runtime.Http.Tests.Integration;

internal sealed class CutStream(Stream inner) : Stream
{
    private int _left = 4;
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override int Read(Span<byte> buffer)
    {
        if (_left <= 0) { throw new IOException("cut"); }
        var n = inner.Read(buffer[..Math.Min(buffer.Length, _left)]);
        _left -= n;
        return n == 0 ? throw new IOException("cut") : n;
    }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_left <= 0) { throw new IOException("cut"); }
        var n = await inner.ReadAsync(buffer[..Math.Min(buffer.Length, _left)], cancellationToken);
        _left -= n;
        return n == 0 ? throw new IOException("cut") : n;
    }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

internal sealed class WatchedStorage(FakeStorage inner, string? prefix = null) : IStorage
{
    private readonly object _gate = new();
    public FakeStorage Inner { get; } = inner;
    public int MaxWrite { get; private set; }
    public int Aborts { get; private set; }
    public ByteRange? LastRead { get; private set; }
    public WritePlan? LastPlan { get; private set; }

    public ItemId Out(ItemId id) => prefix is null ? id : new ItemId(prefix + id.Value);
    private ItemId In(ItemId id) => prefix is null ? id : id.Value is { } v && v.StartsWith(prefix, StringComparison.Ordinal) ? new ItemId(v[prefix.Length..]) : throw new NotFound(id);
    private Item Out(Item item) => item with { Id = Out(item.Id) };
    private WritePlan In(WritePlan plan) => plan with { Source = plan.Source is { } source ? In(source) : null, TargetFolder = plan.TargetFolder is { } folder ? In(folder) : null };

    public Task<StorageDescriptor> Describe(CancellationToken ct = default) => Inner.Describe(ct);
    public async Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default) => [.. (await Inner.Roots(ct)).Select(Out)];
    public async Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
    {
        var page = await Inner.List(In(folder), query, ct);
        return page with { Items = [.. page.Items.Select(Out)] };
    }
    public async Task<Item> Stat(ItemId id, CancellationToken ct = default) => Out(await Inner.Stat(In(id), ct));
    public Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default) { LastRead = range; return Inner.Read(In(id), range, ct); }
    public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default) => Inner.Write(In(plan), ct);
    public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default) => Inner.Search(query, ct);
    public async Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default) => [.. (await Inner.Ancestors(In(id), ct)).Select(Out)];
    public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default) => Inner.OpenRead(In(item), range, ct);
    public async Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
    {
        LastPlan = plan;
        var opened = await Inner.OpenWrite(In(plan), ct);
        return new Measured(opened, count => { lock (_gate) { if (count > MaxWrite) { MaxWrite = count; } } }, () => Aborts++, Out);
    }

    private sealed class Measured(StorageWriteStream inner, Action<int> measure, Action aborted, Func<ItemId, ItemId> bound) : StorageWriteStream(new Counting(inner.Content, measure))
    {
        protected override async Task<ItemId> CommitCore(CancellationToken ct) => bound(await inner.Commit(ct));
        protected override async Task AbortCore(CancellationToken ct) { aborted(); await inner.Abort(ct); }
    }

    private sealed class Counting(Stream inner, Action<int> measure) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) { measure(count); inner.Write(buffer, offset, count); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) { measure(buffer.Length); return inner.WriteAsync(buffer, cancellationToken); }
    }
}
