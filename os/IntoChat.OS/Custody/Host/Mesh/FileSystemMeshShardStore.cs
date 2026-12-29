using IntoChat.Sdk.Storage.Mesh;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IntoChat.Capabilities.Mesh;

public sealed class FileSystemMeshShardStore(string rootDirectory) : IMeshShardStore
{
    private readonly string _rootDirectory = !string.IsNullOrWhiteSpace(rootDirectory)
        ? Path.GetFullPath(rootDirectory)
        : throw new ArgumentException("Root directory must not be null or whitespace.", nameof(rootDirectory));

    private readonly SemaphoreSlim _gate = new(1, 1);

    public async ValueTask PutShardAsync(string ownerScopeId, ShardCid cid, ReadOnlyMemory<byte> ciphertext, long quotaBytes, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        ArgumentOutOfRangeException.ThrowIfNegative(quotaBytes);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var shardsDir = GetShardsDirectory(ownerScopeId);
            var shardPath = Path.Combine(shardsDir, $"{cid.Value}.shard");
            if (File.Exists(shardPath))
            {
                return;
            }

            var usedBytes = ComputeUsedBytes(shardsDir);
            if (usedBytes + ciphertext.Length > quotaBytes)
            {
                throw new MeshQuotaExceededException(
                    $"Mesh shard quota exceeded for scope '{ownerScopeId}': used {usedBytes} + {ciphertext.Length} bytes exceeds quota {quotaBytes} bytes.");
            }

            Directory.CreateDirectory(shardsDir);
            await WriteAtomicAsync(shardPath, ciphertext, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        var shardPath = Path.Combine(GetShardsDirectory(ownerScopeId), $"{cid.Value}.shard");
        if (!File.Exists(shardPath))
        {
            return null;
        }

        return await File.ReadAllBytesAsync(shardPath, ct).ConfigureAwait(false);
    }

    public ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        ct.ThrowIfCancellationRequested();
        var shardPath = Path.Combine(GetShardsDirectory(ownerScopeId), $"{cid.Value}.shard");
        return ValueTask.FromResult(File.Exists(shardPath));
    }

    public ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ComputeUsedBytes(GetShardsDirectory(ownerScopeId)));
    }

    public async ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.BrainId);
        if (manifest.OwnerPublicKeySpki is not { Length: > 0 } || !ZeroKnowledgeShardSealer.VerifyManifest(manifest))
        {
            throw new CryptographicException("EncryptedBrainManifest failed owner key or signature verification.");
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var manifestsDir = GetManifestsDirectory(ownerScopeId);
            var manifestPath = Path.Combine(manifestsDir, $"{HashSegment(manifest.BrainId)}.json");
            if (File.Exists(manifestPath))
            {
                var existingBytes = await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false);
                var existing = JsonSerializer.Deserialize(existingBytes, MeshJsonContext.Default.EncryptedBrainManifest);
                if (existing is not null)
                {
                    if (existing.OwnerPublicKeySpki is not { Length: > 0 }
                        || !CryptographicOperations.FixedTimeEquals(existing.OwnerPublicKeySpki, manifest.OwnerPublicKeySpki))
                    {
                        throw new CryptographicException("EncryptedBrainManifest OwnerPublicKeySpki does not match the existing manifest owner.");
                    }

                    if (manifest.Sequence <= existing.Sequence)
                    {
                        throw new MeshManifestSequenceConflictException(existing.Sequence, manifest.Sequence);
                    }
                }
            }

            Directory.CreateDirectory(manifestsDir);
            var payload = JsonSerializer.SerializeToUtf8Bytes(manifest, MeshJsonContext.Default.EncryptedBrainManifest);
            await WriteAtomicAsync(manifestPath, payload, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScopeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);

        var manifestPath = Path.Combine(GetManifestsDirectory(ownerScopeId), $"{HashSegment(brainId)}.json");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, MeshJsonContext.Default.EncryptedBrainManifest);
    }

    private string GetShardsDirectory(string ownerScopeId) =>
        Path.Combine(_rootDirectory, HashSegment(ownerScopeId), "shards");

    private string GetManifestsDirectory(string ownerScopeId) =>
        Path.Combine(_rootDirectory, HashSegment(ownerScopeId), "manifests");

    private static string HashSegment(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexStringLower(hash);
    }

    private static long ComputeUsedBytes(string shardsDir)
    {
        if (!Directory.Exists(shardsDir))
        {
            return 0;
        }

        long total = 0;
        foreach (var file in Directory.EnumerateFiles(shardsDir, "*.shard"))
        {
            total += new FileInfo(file).Length;
        }

        return total;
    }

    private static async ValueTask WriteAtomicAsync(string destinationPath, ReadOnlyMemory<byte> content, CancellationToken ct)
    {
        var tmpPath = $"{destinationPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true))
            {
                await fs.WriteAsync(content, ct).ConfigureAwait(false);
                await fs.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(tmpPath, destinationPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tmpPath))
                {
                    File.Delete(tmpPath);
                }
            }
            catch
            {
                // Best-effort cleanup of temp file.
            }

            throw;
        }
    }
}
