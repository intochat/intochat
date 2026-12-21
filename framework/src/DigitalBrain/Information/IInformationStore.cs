using System.Collections.Concurrent;

namespace DigitalBrain.Information;

public interface IInformationStore
{
    ValueTask<Cid> PutAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default);

    ValueTask<Stream?> OpenReadAsync(Cid cid, CancellationToken ct = default);

    ValueTask<bool> ExistsAsync(Cid cid, CancellationToken ct = default);
}

public sealed class InMemoryInformationStore : IInformationStore
{
    private readonly ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

    public ValueTask<Cid> PutAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cid = Cid.Compute(data.Span);
        _ = _blobs.TryAdd(cid.Sha256Hex, data.ToArray());
        return ValueTask.FromResult(cid);
    }

    public ValueTask<Stream?> OpenReadAsync(Cid cid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(cid.Sha256Hex) || !_blobs.TryGetValue(cid.Sha256Hex, out var bytes))
        {
            return ValueTask.FromResult<Stream?>(null);
        }

        return ValueTask.FromResult<Stream?>(new MemoryStream(bytes, writable: false));
    }

    public ValueTask<bool> ExistsAsync(Cid cid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(!string.IsNullOrEmpty(cid.Sha256Hex) && _blobs.ContainsKey(cid.Sha256Hex));
    }
}

public sealed class LocalCasInformationStore : IInformationStore
{
    private readonly string _rootDirectory;

    public LocalCasInformationStore(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        _rootDirectory = Path.GetFullPath(rootDirectory);
        _ = Directory.CreateDirectory(_rootDirectory);
    }

    public async ValueTask<Cid> PutAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var cid = Cid.Compute(data.Span);
        var targetPath = ResolveShardPath(cid.Sha256Hex);
        if (File.Exists(targetPath)) { return cid; }

        var shardDir = Path.GetDirectoryName(targetPath)!;
        _ = Directory.CreateDirectory(shardDir);
        var tempPath = Path.Combine(shardDir, $".tmp-{Guid.NewGuid():N}");
        await File.WriteAllBytesAsync(tempPath, data.ToArray(), ct);
        File.Move(tempPath, targetPath, overwrite: true);
        return cid;
    }

    public ValueTask<Stream?> OpenReadAsync(Cid cid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(cid.Sha256Hex)) { return ValueTask.FromResult<Stream?>(null); }
        var path = ResolveShardPath(cid.Sha256Hex);
        if (!File.Exists(path)) { return ValueTask.FromResult<Stream?>(null); }
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        return ValueTask.FromResult<Stream?>(stream);
    }

    public ValueTask<bool> ExistsAsync(Cid cid, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(!string.IsNullOrEmpty(cid.Sha256Hex) && File.Exists(ResolveShardPath(cid.Sha256Hex)));
    }

    private string ResolveShardPath(string sha256Hex)
        => Path.Combine(_rootDirectory, sha256Hex[..2], sha256Hex);
}
