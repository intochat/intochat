using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace DigitalBrain.Capabilities.Mesh;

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
        if (ShardCid.Compute(ciphertext.Span) != cid) { throw new CryptographicException($"Shard payload does not match declared CID '{cid}'."); }
        lock (_sync)
        {
            var bucket = _shards.GetOrAdd(ownerScopeId, static _ => new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal));
            if (bucket.ContainsKey(cid.Value)) { return ValueTask.CompletedTask; }
            var effectiveCap = quotaBytes > 0 ? Math.Min(quotaBytes, _hostMaxBytesPerOwner) : _hostMaxBytesPerOwner;
            var used = bucket.Values.Sum(static b => (long)b.Length);
            if (used + ciphertext.Length > effectiveCap) { throw new MeshQuotaExceededException($"Storing {ciphertext.Length} bytes would exceed quota ({used}/{effectiveCap} bytes)."); }
            bucket[cid.Value] = ciphertext.ToArray();
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
        => ValueTask.FromResult(_shards.TryGetValue(ownerScopeId, out var bucket) && bucket.TryGetValue(cid.Value, out var bytes)
            ? (byte[])bytes.Clone() : null);

    public ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
        => ValueTask.FromResult(_shards.TryGetValue(ownerScopeId, out var bucket) && bucket.ContainsKey(cid.Value));

    public ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default)
        => ValueTask.FromResult(_shards.TryGetValue(ownerScopeId, out var bucket) ? bucket.Values.Sum(static b => (long)b.Length) : 0L);

    public ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        ArgumentNullException.ThrowIfNull(manifest);
        if (!ZeroKnowledgeShardSealer.VerifyManifest(manifest)) { throw new CryptographicException("EncryptedBrainManifest signature verification failed."); }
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
