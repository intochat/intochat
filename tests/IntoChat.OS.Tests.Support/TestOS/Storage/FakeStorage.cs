using System.Collections.Concurrent;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Testing.Conformance.Storage;

namespace DigitalBrain.Testing;

public sealed class FakeStorage(string label = "Fake storage", Quota? quota = null, ItemFlags flags = InMemoryStorage.AllFlags, TimeProvider? time = null)
    : InMemoryStorage(label, quota, flags, null, time, "fake"), IStorage
{
    private readonly ConcurrentQueue<string> _calls = new();
    private int _maxSingleRead;

    public IReadOnlyList<string> Calls => [.. _calls];

    public bool Seekable { get; set; } = true;

    public int MaxSingleRead => Volatile.Read(ref _maxSingleRead);

    public new async Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
    {
        var inner = await base.OpenRead(item, range, ct).ConfigureAwait(false);
        var seekable = Seekable;
        return new StorageReadStream(new MeasuredStream(inner.Content, seekable, Measure), inner.Length, inner.ContentType, inner.ETag, seekable && inner.CanSeek, inner.Modified);
    }

    protected override void OnCall(string member) => _calls.Enqueue(member);

    private void Measure(int count)
    {
        var seen = Volatile.Read(ref _maxSingleRead);
        while (count > seen)
        {
            var was = Interlocked.CompareExchange(ref _maxSingleRead, count, seen);
            if (was == seen) { return; }
            seen = was;
        }
    }

    private sealed class MeasuredStream(Stream inner, bool seekable, Action<int> measure) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => seekable;

        public override bool CanWrite => false;

        public override long Length => seekable ? inner.Length : throw new NotSupportedException("The stream is forward-only.");

        public override long Position
        {
            get => seekable ? inner.Position : throw new NotSupportedException("The stream is forward-only.");
            set => _ = seekable ? inner.Position = value : throw new NotSupportedException("The stream is forward-only.");
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            measure(count);
            return inner.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            measure(buffer.Length);
            return inner.Read(buffer);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            measure(buffer.Length);
            return inner.ReadAsync(buffer, cancellationToken);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            measure(count);
            return inner.ReadAsync(buffer, offset, count, cancellationToken);
        }

        public override long Seek(long offset, SeekOrigin origin)
            => seekable ? inner.Seek(offset, origin) : throw new NotSupportedException("The stream is forward-only.");

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { inner.Dispose(); }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}

public static class TestOSStorageExtensions
{
    public static TestOS WithStorage(this TestOS os, string name, IStorage storage)
    {
        ArgumentNullException.ThrowIfNull(os);
        return os.With(name, storage);
    }

    public static TestOS WithStorage(this TestOS os, string name, string? label = null, Quota? quota = null, Action<FakeStorage>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(os);
        var fake = new FakeStorage(label ?? name, quota, time: os.Clock);
        configure?.Invoke(fake);
        return os.With<IStorage>(name, fake);
    }
}
