using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Invocation;

namespace DigitalBrain.Capabilities.Mesh;

internal static class ShardManifestSigner
{
    private const string ManifestDomainPrefix = "digitalbrain-mesh-manifest-v1\n";

    public static EncryptedBrainManifest SignManifest(
        BrainId brainId, long sequence, IReadOnlyList<ShardCid> orderedShards, long totalCiphertextBytes, DateTimeOffset createdAtUtc, ECDsa ownerSigningKey)
    {
        ArgumentNullException.ThrowIfNull(orderedShards);
        ArgumentNullException.ThrowIfNull(ownerSigningKey);
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        ArgumentOutOfRangeException.ThrowIfNegative(totalCiphertextBytes);
        var spki = ownerSigningKey.ExportSubjectPublicKeyInfo();
        BrainPublicKeyValidation.ValidateNistP256SigningKey(spki);
        var cids = orderedShards.Select(static c => c.Value).ToArray();
        var canonical = BuildCanonicalManifestBytes(brainId.Value, sequence, cids, totalCiphertextBytes, createdAtUtc);
        var signature = ownerSigningKey.SignData(canonical, HashAlgorithmName.SHA256);
        return new EncryptedBrainManifest(brainId.Value, sequence, cids, totalCiphertextBytes, createdAtUtc, spki, signature);
    }

    public static async ValueTask<EncryptedBrainManifest> SignManifestAsync(
        BrainId brainId, long sequence, IReadOnlyList<ShardCid> orderedShards, long totalCiphertextBytes, DateTimeOffset createdAtUtc, IBrainKeySigner signer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(orderedShards);
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentOutOfRangeException.ThrowIfNegative(sequence);
        ArgumentOutOfRangeException.ThrowIfNegative(totalCiphertextBytes);
        var publicKeys = await signer.GetPublicKeysAsync(brainId, ct).ConfigureAwait(false);
        BrainPublicKeyValidation.ValidateNistP256SigningKey(publicKeys.SigningKey);
        var cids = orderedShards.Select(static c => c.Value).ToArray();
        var canonical = BuildCanonicalManifestBytes(brainId.Value, sequence, cids, totalCiphertextBytes, createdAtUtc);
        var signature = await signer.SignDataAsync(brainId, canonical, ct).ConfigureAwait(false);
        return new EncryptedBrainManifest(brainId.Value, sequence, cids, totalCiphertextBytes, createdAtUtc, publicKeys.SigningKey, signature);
    }

    public static bool VerifyManifest(EncryptedBrainManifest manifest, ReadOnlySpan<byte> expectedOwnerSigningSpki)
    {
        if (!HasValidManifestShape(manifest, expectedOwnerSigningSpki)) { return false; }
        try
        {
            BrainPublicKeyValidation.ValidateNistP256SigningKey(manifest.OwnerPublicKeySpki);
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(manifest.OwnerPublicKeySpki, out _);
            var canonical = BuildCanonicalManifestBytes(manifest.BrainId, manifest.Sequence, manifest.OrderedShardCids, manifest.TotalCiphertextBytes, manifest.CreatedAtUtc);
            return ecdsa.VerifyData(canonical, manifest.OwnerSignature, HashAlgorithmName.SHA256);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static bool HasValidManifestShape(EncryptedBrainManifest manifest, ReadOnlySpan<byte> expectedOwnerSigningSpki)
    {
        if (manifest is null || !BrainId.IsValid(manifest.BrainId) || manifest.Sequence < 0 || manifest.TotalCiphertextBytes < 0
            || manifest.OrderedShardCids is null || manifest.OwnerPublicKeySpki is null || manifest.OwnerSignature is null)
        {
            return false;
        }
        if (!expectedOwnerSigningSpki.IsEmpty && !CryptographicOperations.FixedTimeEquals(manifest.OwnerPublicKeySpki, expectedOwnerSigningSpki))
        {
            return false;
        }
        foreach (var cid in manifest.OrderedShardCids)
        {
            if (!ShardCid.IsValidHex(cid)) { return false; }
        }
        return true;
    }

    private static byte[] BuildCanonicalManifestBytes(string brainId, long sequence, string[] orderedCids, long totalCiphertextBytes, DateTimeOffset createdAtUtc)
    {
        var sb = new StringBuilder();
        sb.Append(ManifestDomainPrefix).Append(brainId).Append('\n').Append(sequence).Append('\n').Append(totalCiphertextBytes).Append('\n')
            .Append(createdAtUtc.ToUnixTimeMilliseconds()).Append('\n');
        Span<byte> countBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(countBuf, orderedCids.Length);
        sb.Append(Convert.ToHexStringLower(countBuf)).Append('\n');
        foreach (var cid in orderedCids) { sb.Append(cid).Append('\n'); }
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}
