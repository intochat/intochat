using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage.Confinement;

namespace DigitalBrain.Capabilities.Mesh;

public sealed class MeshQuotaExceededException(string message) : InvalidOperationException(message);

public sealed class MeshManifestSequenceConflictException(long existingSequence, long attemptedSequence)
    : InvalidOperationException($"Manifest sequence {attemptedSequence} must be strictly greater than existing sequence {existingSequence}.")
{
    public long ExistingSequence { get; } = existingSequence;
    public long AttemptedSequence { get; } = attemptedSequence;
}

/// <summary>
/// Zero-knowledge encrypted shard and signed manifest repository.
/// Implementations (local friend disk, NAS, or Cloud Blob Storage) store only opaque ciphertext and signed manifests.
/// </summary>
public interface IMeshShardStore
{
    ValueTask PutShardAsync(string ownerScopeId, ShardCid cid, ReadOnlyMemory<byte> ciphertext, long quotaBytes, CancellationToken ct = default);
    ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default);
    ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default);
    ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default);
    ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default);
    ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default);
}

/// <summary>
/// Opt-in sandboxed compute execution port for peers that explicitly grant <c>mesh.compute.*</c>.
/// </summary>
public interface IMeshComputeExecutor
{
    Task<MeshComputeResponse> ExecuteAsync(MeshComputeRequest request, CancellationToken ct = default);
}

/// <summary>
/// Streaming opt-in sandboxed compute execution port (<c>POST /mesh/v1/compute/stream</c>) emitting
/// <see cref="MeshComputeStreamDelta"/> NDJSON frames per generated token.
/// </summary>
public interface IStreamingMeshComputeExecutor
{
    IAsyncEnumerable<MeshComputeStreamDelta> StreamAsync(MeshComputeRequest request, CancellationToken ct = default);
}

/// <summary>
/// Confined local filesystem <see cref="IMeshShardStore"/> for hosting a friend's encrypted backup shards on a PC or NAS.
/// Uses <see cref="PathConfinement.ResolveUnder"/> and atomic temp-file renames; zero plaintext ever touches disk.
/// </summary>
public sealed class FileSystemMeshShardStore : IMeshShardStore, IDisposable
{
    private readonly string _rootDirectory;
    private readonly long _hostMaxBytesPerOwner;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public FileSystemMeshShardStore(string rootDirectory, long hostMaxBytesPerOwner = 10L * 1024 * 1024 * 1024)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hostMaxBytesPerOwner);
        _rootDirectory = Path.GetFullPath(rootDirectory);
        _hostMaxBytesPerOwner = hostMaxBytesPerOwner;
        Directory.CreateDirectory(_rootDirectory);
    }

    public async ValueTask PutShardAsync(string ownerScopeId, ShardCid cid, ReadOnlyMemory<byte> ciphertext, long quotaBytes, CancellationToken ct = default)
    {
        if (ShardCid.Compute(ciphertext.Span) != cid)
        {
            throw new CryptographicException($"Shard payload does not match declared CID '{cid}'.");
        }

        var shardPath = ResolveShardPath(ownerScopeId, cid);
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(shardPath))
            {
                return; // Content-addressed idempotency.
            }

            var effectiveCap = quotaBytes > 0 ? Math.Min(quotaBytes, _hostMaxBytesPerOwner) : _hostMaxBytesPerOwner;
            var used = ComputeOwnerBytesUnsafe(ownerScopeId);
            if (used + ciphertext.Length > effectiveCap)
            {
                throw new MeshQuotaExceededException($"Storing {ciphertext.Length} bytes would exceed quota ({used}/{effectiveCap} bytes).");
            }

            var directory = Path.GetDirectoryName(shardPath)!;
            Directory.CreateDirectory(directory);
            var tempPath = PathConfinement.ResolveUnder(_rootDirectory, $"{OwnerBucket(ownerScopeId)}/tmp/{Guid.NewGuid():N}.part", refuseLinks: true);
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
            await File.WriteAllBytesAsync(tempPath, ciphertext.ToArray(), ct).ConfigureAwait(false);
            File.Move(tempPath, shardPath, overwrite: true);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
    {
        var shardPath = ResolveShardPath(ownerScopeId, cid);
        if (!File.Exists(shardPath))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(shardPath, ct).ConfigureAwait(false);
        if (ShardCid.Compute(bytes) != cid)
        {
            throw new CryptographicException($"Stored shard '{cid}' failed integrity verification.");
        }

        return bytes;
    }

    public ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
        => ValueTask.FromResult(File.Exists(ResolveShardPath(ownerScopeId, cid)));

    public ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default)
        => ValueTask.FromResult(ComputeOwnerBytesUnsafe(ownerScopeId));

    public async ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (!ZeroKnowledgeShardSealer.VerifyManifest(manifest))
        {
            throw new CryptographicException("EncryptedBrainManifest signature verification failed.");
        }

        var manifestPath = ResolveManifestPath(ownerScopeId, manifest.BrainId);
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(manifestPath))
            {
                var existingJson = await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false);
                var existing = JsonSerializer.Deserialize(existingJson, MeshJsonContext.Default.EncryptedBrainManifest);
                if (existing is not null && manifest.Sequence <= existing.Sequence)
                {
                    throw new MeshManifestSequenceConflictException(existing.Sequence, manifest.Sequence);
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
            var tempPath = PathConfinement.ResolveUnder(_rootDirectory, $"{OwnerBucket(ownerScopeId)}/tmp/{Guid.NewGuid():N}.manifest", refuseLinks: true);
            Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, MeshJsonContext.Default.EncryptedBrainManifest);
            await File.WriteAllBytesAsync(tempPath, bytes, ct).ConfigureAwait(false);
            File.Move(tempPath, manifestPath, overwrite: true);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public async ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default)
    {
        if (!BrainId.IsValid(brainId))
        {
            return null;
        }

        var manifestPath = ResolveManifestPath(ownerScopeId, brainId);
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false);
        var manifest = JsonSerializer.Deserialize(bytes, MeshJsonContext.Default.EncryptedBrainManifest);
        if (manifest is null || !ZeroKnowledgeShardSealer.VerifyManifest(manifest))
        {
            throw new CryptographicException("Stored EncryptedBrainManifest failed signature verification.");
        }

        return manifest;
    }

    private long ComputeOwnerBytesUnsafe(string ownerScopeId)
    {
        var shardsRoot = PathConfinement.ResolveUnder(_rootDirectory, $"{OwnerBucket(ownerScopeId)}/shards", refuseLinks: true);
        if (!Directory.Exists(shardsRoot))
        {
            return 0;
        }

        long total = 0;
        foreach (var file in Directory.EnumerateFiles(shardsRoot, "*.bin", SearchOption.AllDirectories))
        {
            total += new FileInfo(file).Length;
        }

        return total;
    }

    private string ResolveShardPath(string ownerScopeId, ShardCid cid)
    {
        var hex = cid.Value;
        return PathConfinement.ResolveUnder(_rootDirectory, $"{OwnerBucket(ownerScopeId)}/shards/{hex[..2]}/{hex}.bin", refuseLinks: true);
    }

    private string ResolveManifestPath(string ownerScopeId, string brainId)
    {
        if (!BrainId.IsValid(brainId))
        {
            throw new ArgumentException("Invalid brain identifier.", nameof(brainId));
        }

        var brainHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(brainId)));
        return PathConfinement.ResolveUnder(_rootDirectory, $"{OwnerBucket(ownerScopeId)}/manifests/{brainHash}.json", refuseLinks: true);
    }

    private static string OwnerBucket(string ownerScopeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ownerScopeId)))[..32];
    }

    public void Dispose() => _writeGate.Dispose();
}

/// <summary>
/// Thread-safe in-memory <see cref="IMeshShardStore"/> for unit and simulation tests.
/// </summary>
public sealed class InMemoryMeshShardStore : IMeshShardStore
{
    private readonly long _hostMaxBytesPerOwner;
    private readonly Lock _sync = new();
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte[]>> _shards = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string Owner, string BrainId), EncryptedBrainManifest> _manifests = new();

    public InMemoryMeshShardStore(long hostMaxBytesPerOwner = 1024L * 1024 * 1024)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hostMaxBytesPerOwner);
        _hostMaxBytesPerOwner = hostMaxBytesPerOwner;
    }

    public ValueTask PutShardAsync(string ownerScopeId, ShardCid cid, ReadOnlyMemory<byte> ciphertext, long quotaBytes, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        if (ShardCid.Compute(ciphertext.Span) != cid)
        {
            throw new CryptographicException($"Shard payload does not match declared CID '{cid}'.");
        }

        lock (_sync)
        {
            var bucket = _shards.GetOrAdd(ownerScopeId, static _ => new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal));
            if (bucket.ContainsKey(cid.Value))
            {
                return ValueTask.CompletedTask;
            }

            var effectiveCap = quotaBytes > 0 ? Math.Min(quotaBytes, _hostMaxBytesPerOwner) : _hostMaxBytesPerOwner;
            var used = bucket.Values.Sum(static b => (long)b.Length);
            if (used + ciphertext.Length > effectiveCap)
            {
                throw new MeshQuotaExceededException($"Storing {ciphertext.Length} bytes would exceed quota ({used}/{effectiveCap} bytes).");
            }

            bucket[cid.Value] = ciphertext.ToArray();
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
    {
        if (_shards.TryGetValue(ownerScopeId, out var bucket) && bucket.TryGetValue(cid.Value, out var bytes))
        {
            return ValueTask.FromResult<byte[]?>((byte[])bytes.Clone());
        }

        return ValueTask.FromResult<byte[]?>(null);
    }

    public ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
        => ValueTask.FromResult(_shards.TryGetValue(ownerScopeId, out var bucket) && bucket.ContainsKey(cid.Value));

    public ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default)
        => ValueTask.FromResult(_shards.TryGetValue(ownerScopeId, out var bucket) ? bucket.Values.Sum(static b => (long)b.Length) : 0L);

    public ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        ArgumentNullException.ThrowIfNull(manifest);
        if (!ZeroKnowledgeShardSealer.VerifyManifest(manifest))
        {
            throw new CryptographicException("EncryptedBrainManifest signature verification failed.");
        }

        lock (_sync)
        {
            var key = (ownerScopeId, manifest.BrainId);
            if (_manifests.TryGetValue(key, out var existing) && manifest.Sequence <= existing.Sequence)
            {
                throw new MeshManifestSequenceConflictException(existing.Sequence, manifest.Sequence);
            }

            _manifests[key] = manifest;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default)
        => ValueTask.FromResult(_manifests.TryGetValue((ownerScopeId, brainId), out var manifest) ? manifest : null);
}
