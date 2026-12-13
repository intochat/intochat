using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

/// <summary>
/// Zero-knowledge encrypted storage metering decorator around <see cref="IMeshShardStore"/> (#979):
/// records newly stored ciphertext bytes in <c>gib</c> (<c>bytes / 1_073_741_824m</c>) under <see cref="CostKind.Storage"/>
/// using a one-way SHA-256 hash of <c>(ownerScopeId, cid)</c> as the idempotent <c>costId</c>, without ever reading,
/// decrypting, or logging plaintext shard contents or graph structure!
/// </summary>
public sealed class MeteredMeshShardStore(
    IMeshShardStore inner,
    ICostMeter meter,
    Funding funding,
    string storageItemName = "confidential-mesh-shard-gib") : IMeshShardStore
{
    public const decimal BytesPerGiB = 1_073_741_824m;

    private readonly IMeshShardStore _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly ICostMeter _meter = meter ?? throw new ArgumentNullException(nameof(meter));

    public async ValueTask PutShardAsync(
        string ownerScopeId,
        ShardCid cid,
        ReadOnlyMemory<byte> ciphertext,
        long quotaBytes,
        CancellationToken ct = default)
    {
        var alreadyExisted = await _inner.HasShardAsync(ownerScopeId, cid, ct).ConfigureAwait(false);
        await _inner.PutShardAsync(ownerScopeId, cid, ciphertext, quotaBytes, ct).ConfigureAwait(false);

        if (!alreadyExisted && ciphertext.Length > 0)
        {
            var gibQuantity = ciphertext.Length / BytesPerGiB;
            var ownerHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ownerScopeId)))[..16];
            var costId = $"shard:{ownerHash}:{cid.Value[..24]}";
            _ = await _meter.RecordAsync(
                CostKind.Storage,
                storageItemName,
                gibQuantity,
                "gib",
                funding,
                costId,
                ct).ConfigureAwait(false);
        }
    }

    public ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
        => _inner.GetShardAsync(ownerScopeId, cid, ct);

    public ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
        => _inner.HasShardAsync(ownerScopeId, cid, ct);

    public ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default)
        => _inner.GetUsedBytesAsync(ownerScopeId, ct);

    public ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default)
        => _inner.PutManifestAsync(ownerScopeId, manifest, ct);

    public ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default)
        => _inner.GetManifestAsync(ownerScopeId, brainId, ct);
}
