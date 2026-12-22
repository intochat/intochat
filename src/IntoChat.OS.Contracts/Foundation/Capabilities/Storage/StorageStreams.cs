namespace DigitalBrain.Capabilities.Storage;

public sealed class StorageReadStream(Stream content, long? length, string contentType, string? eTag, bool canSeek, DateTimeOffset? modified) : IAsyncDisposable
{
    public Stream Content { get; } = content ?? throw new ArgumentNullException(nameof(content));

    public long? Length { get; } = length;

    public string ContentType { get; } = contentType;

    public string? ETag { get; } = eTag;

    public bool CanSeek { get; } = canSeek;

    public DateTimeOffset? Modified { get; } = modified;

    public ValueTask DisposeAsync() => Content.DisposeAsync();
}

public abstract class StorageWriteStream : IAsyncDisposable
{
    private int _state;

    protected StorageWriteStream(Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Content = content;
    }

    public Stream Content { get; }

    public async Task<ItemId> Commit(CancellationToken ct = default)
    {
        if (Interlocked.CompareExchange(ref _state, 1, 0) != 0)
        {
            throw new InvalidOperationException("The write is already committed or aborted.");
        }
        try { return await CommitCore(ct).ConfigureAwait(false); }
        catch (Exception error)
        {
            Interlocked.Exchange(ref _state, 2);
            try { await AbortCore(CancellationToken.None).ConfigureAwait(false); }
            catch (Exception cleanupError) when (cleanupError is not OutOfMemoryException)
            { error.Data["StorageAbortFailure"] = cleanupError; }
            throw;
        }
    }

    public async Task Abort(CancellationToken ct = default)
    {
        if (Interlocked.CompareExchange(ref _state, 2, 0) == 0)
        {
            await AbortCore(ct).ConfigureAwait(false);
        }
    }

    protected abstract Task<ItemId> CommitCore(CancellationToken ct);

    protected abstract Task AbortCore(CancellationToken ct);

    public async ValueTask DisposeAsync()
    {
        try { await Abort(CancellationToken.None).ConfigureAwait(false); }
        finally
        {
            await Content.DisposeAsync().ConfigureAwait(false);
            GC.SuppressFinalize(this);
        }
    }
}
