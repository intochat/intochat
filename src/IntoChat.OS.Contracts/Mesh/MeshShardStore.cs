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

public interface IMeshShardStore
{
    ValueTask PutShardAsync(string ownerScopeId, ShardCid cid, ReadOnlyMemory<byte> ciphertext, long quotaBytes, CancellationToken ct = default);
    ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default);
    ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default);
    ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default);
    ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default);
    ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default);
}

public interface IMeshComputeExecutor
{
    Task<MeshComputeResponse> ExecuteAsync(MeshComputeRequest request, CancellationToken ct = default);
}

public interface IStreamingMeshComputeExecutor
{
    IAsyncEnumerable<MeshComputeStreamDelta> StreamAsync(MeshComputeRequest request, CancellationToken ct = default);
}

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
        if (ShardCid.Compute(ciphertext.Span) != cid) { throw new CryptographicException($"Shard payload does not match declared CID '{cid}'."); }
        var shardPath = ResolveShardPath(ownerScopeId, cid);
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(shardPath)) { return; }
            var effectiveCap = quotaBytes > 0 ? Math.Min(quotaBytes, _hostMaxBytesPerOwner) : _hostMaxBytesPerOwner;
            var used = ComputeOwnerBytesUnsafe(ownerScopeId);
            if (used + ciphertext.Length > effectiveCap) { throw new MeshQuotaExceededException($"Storing {ciphertext.Length} bytes would exceed quota ({used}/{effectiveCap} bytes)."); }
            await AtomicWriteAsync(ownerScopeId, shardPath, ciphertext.ToArray(), "part", ct).ConfigureAwait(false);
        }
        finally { _writeGate.Release(); }
    }

    public async ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
    {
        var shardPath = ResolveShardPath(ownerScopeId, cid);
        if (!File.Exists(shardPath)) { return null; }
        var bytes = await File.ReadAllBytesAsync(shardPath, ct).ConfigureAwait(false);
        return ShardCid.Compute(bytes) == cid ? bytes : throw new CryptographicException($"Stored shard '{cid}' failed integrity verification.");
    }

    public ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
        => ValueTask.FromResult(File.Exists(ResolveShardPath(ownerScopeId, cid)));

    public ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default)
        => ValueTask.FromResult(ComputeOwnerBytesUnsafe(ownerScopeId));

    public async ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        if (!ZeroKnowledgeShardSealer.VerifyManifest(manifest)) { throw new CryptographicException("EncryptedBrainManifest signature verification failed."); }
        var manifestPath = ResolveManifestPath(ownerScopeId, manifest.BrainId);
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(manifestPath))
            {
                var existing = JsonSerializer.Deserialize(await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false), MeshJsonContext.Default.EncryptedBrainManifest);
                if (existing is not null && manifest.Sequence <= existing.Sequence) { throw new MeshManifestSequenceConflictException(existing.Sequence, manifest.Sequence); }
            }
            var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, MeshJsonContext.Default.EncryptedBrainManifest);
            await AtomicWriteAsync(ownerScopeId, manifestPath, bytes, "manifest", ct).ConfigureAwait(false);
        }
        finally { _writeGate.Release(); }
    }

    public async ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default)
    {
        if (!BrainId.IsValid(brainId)) { return null; }
        var manifestPath = ResolveManifestPath(ownerScopeId, brainId);
        if (!File.Exists(manifestPath)) { return null; }
        var bytes = await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false);
        var manifest = JsonSerializer.Deserialize(bytes, MeshJsonContext.Default.EncryptedBrainManifest);
        if (manifest is null || !ZeroKnowledgeShardSealer.VerifyManifest(manifest))
        {
            throw new CryptographicException("Stored EncryptedBrainManifest failed signature verification.");
        }
        return manifest;
    }

    private async Task AtomicWriteAsync(string ownerScopeId, string destinationPath, byte[] bytes, string suffix, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        var tempPath = PathConfinement.ResolveUnder(_rootDirectory, $"{OwnerBucket(ownerScopeId)}/tmp/{Guid.NewGuid():N}.{suffix}", refuseLinks: true);
        Directory.CreateDirectory(Path.GetDirectoryName(tempPath)!);
        await File.WriteAllBytesAsync(tempPath, bytes, ct).ConfigureAwait(false);
        File.Move(tempPath, destinationPath, overwrite: true);
    }

    private long ComputeOwnerBytesUnsafe(string ownerScopeId)
    {
        var shardsRoot = PathConfinement.ResolveUnder(_rootDirectory, $"{OwnerBucket(ownerScopeId)}/shards", refuseLinks: true);
        return Directory.Exists(shardsRoot) ? Directory.EnumerateFiles(shardsRoot, "*.bin", SearchOption.AllDirectories).Sum(static f => new FileInfo(f).Length) : 0L;
    }

    private string ResolveShardPath(string ownerScopeId, ShardCid cid)
        => PathConfinement.ResolveUnder(_rootDirectory, $"{OwnerBucket(ownerScopeId)}/shards/{cid.Value[..2]}/{cid.Value}.bin", refuseLinks: true);

    private string ResolveManifestPath(string ownerScopeId, string brainId)
    {
        if (!BrainId.IsValid(brainId)) { throw new ArgumentException("Invalid brain identifier.", nameof(brainId)); }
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
