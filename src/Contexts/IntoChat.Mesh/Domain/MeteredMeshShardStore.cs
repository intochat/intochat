using System.Security.Cryptography;
using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

public sealed class MeteredMeshShardStore(
    IMeshShardStore inner,
    ICostMeter meter,
    Funding funding,
    string storageItemName = "confidential-mesh-shard-gib",
    ReciprocityLedger? reciprocityLedger = null) : IMeshShardStore
{
    public const decimal BytesPerGiB = 1_073_741_824m;

    private readonly IMeshShardStore _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    private readonly ICostMeter _meter = meter ?? throw new ArgumentNullException(nameof(meter));
    private readonly ReciprocityLedger? _reciprocityLedger = reciprocityLedger;

    public async ValueTask PutShardAsync(
        string ownerScopeId, ShardCid cid, ReadOnlyMemory<byte> ciphertext, long quotaBytes, CancellationToken ct = default)
    {
        var alreadyExisted = await _inner.HasShardAsync(ownerScopeId, cid, ct).ConfigureAwait(false);
        await _inner.PutShardAsync(ownerScopeId, cid, ciphertext, quotaBytes, ct).ConfigureAwait(false);
        if (!alreadyExisted && ciphertext.Length > 0)
        {
            var gibQuantity = ciphertext.Length / BytesPerGiB;
            var ownerHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(ownerScopeId)))[..16];
            _ = await _meter.RecordAsync(CostKind.Storage, storageItemName, gibQuantity, "gib", funding, $"shard:{ownerHash}:{cid.Value[..24]}", ct).ConfigureAwait(false);
            _ = _reciprocityLedger?.RecordWorkReceipt(new WorkReceipt(
                $"put:{ownerHash}:{cid.Value[..16]}",
                new BrainId("local-host"),
                "local",
                new BrainId(ownerScopeId),
                ownerScopeId,
                ReciprocityResourceKind.StorageBytes,
                ciphertext.Length,
                DateTimeOffset.UtcNow));
        }
    }

    public ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
    {
        if (_reciprocityLedger is not null
            && !_reciprocityLedger.IsWithinDebtQuota(new BrainId(ownerScopeId), ownerScopeId, ReciprocityResourceKind.StorageBytes))
        {
            throw new InvalidOperationException("Peer exceeded reciprocity storage debt quota.");
        }

        return _inner.GetShardAsync(ownerScopeId, cid, ct);
    }

    public ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default)
        => _inner.HasShardAsync(ownerScopeId, cid, ct);

    public ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default)
        => _inner.GetUsedBytesAsync(ownerScopeId, ct);

    public ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default)
        => _inner.PutManifestAsync(ownerScopeId, manifest, ct);

    public ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default)
        => _inner.GetManifestAsync(ownerScopeId, brainId, ct);
}
