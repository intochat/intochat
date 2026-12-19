using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;

namespace IntoChat.OS.Modules.LocalDisk;

internal sealed partial class ConfinedDiskStorage
{
    private sealed partial class WriteHandle(ConfinedDiskStorage owner, WritePlan plan, string stage, Stream stream) : StorageWriteStream(stream)
    {
        protected override async Task<ItemId> CommitCore(CancellationToken ct)
        {
            try
            {
                await Content.FlushAsync(ct).ConfigureAwait(false);
                await Content.DisposeAsync().ConfigureAwait(false);
                return await owner.Commit(stage, plan, ct).ConfigureAwait(false);
            }
            finally
            {
                owner.Cleanup(stage);
            }
        }

        protected override async Task AbortCore(CancellationToken ct)
        {
            await Content.DisposeAsync().ConfigureAwait(false);
            owner.Cleanup(stage);
        }
    }

    private sealed partial record ConfinedDiskOperation(WritePlan Plan, long? Bytes, string? Sha256) : OperationPlan(Plan.DryRun);

    private sealed partial class BoundedWriteStream(Stream inner, long maxBytes, ItemId? targetFolder) : Stream
    {
        private long _written;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _written;
        public override long Position { get => _written; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_written + count > maxBytes)
            {
                throw new QuotaExceeded(targetFolder);
            }

            inner.Write(buffer, offset, count);
            _written += count;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_written + buffer.Length > maxBytes)
            {
                throw new QuotaExceeded(targetFolder);
            }

            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            _written += buffer.Length;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }
        }

        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private sealed partial class BoundedStream(Stream inner, long length) : Stream
    {
        private readonly long _length = length;
        private long _left = length;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => _length - _left; set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_left <= 0)
            {
                return 0;
            }

            var read = inner.Read(buffer, offset, (int)Math.Min(count, _left));
            _left -= read;
            return read;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_left <= 0)
            {
                return 0;
            }

            var read = await inner.ReadAsync(buffer[..(int)Math.Min(buffer.Length, _left)], cancellationToken).ConfigureAwait(false);
            _left -= read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }
        }

        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
