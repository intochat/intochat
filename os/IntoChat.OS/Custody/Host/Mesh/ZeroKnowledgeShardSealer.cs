using IntoChat.Sdk.Storage.Mesh;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;

namespace IntoChat.Capabilities.Mesh;

public static class ZeroKnowledgeShardSealer
{
    public const byte ShardFrameVersion = 1;
    private const int SyntheticSaltSize = 32;
    private const int HeaderSize = 1 + SyntheticSaltSize;
    private const int Overhead = HeaderSize + Aead.TagSize;
    private const string HkdfRootPrefix = "digitalbrain-mesh-shard-root-v1:";
    private const string HkdfChunkPrefix = "digitalbrain-mesh-shard-chunk-v1:";
    private const string ManifestDomainPrefix = "digitalbrain-mesh-manifest-v1\n";

    public static (byte[] MacKey, byte[] EncKey) DeriveBrainKeys(ReadOnlySpan<byte> masterKey, BrainId brainId)
    {
        if (masterKey.Length < Aead.KeySize)
        {
            throw new ArgumentException($"Master key must be at least {Aead.KeySize} bytes.", nameof(masterKey));
        }
        Span<byte> material = stackalloc byte[64];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, masterKey, material, salt: [], info: Encoding.UTF8.GetBytes(HkdfRootPrefix + brainId.Value));
        var macKey = material[..32].ToArray();
        var encKey = material[32..].ToArray();
        CryptographicOperations.ZeroMemory(material);
        return (macKey, encKey);
    }

    public static (ShardCid Cid, byte[] Ciphertext) SealShard(ReadOnlySpan<byte> masterKey, BrainId brainId, long shardIndex, ReadOnlySpan<byte> plaintext)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(shardIndex);
        var (macKey, encKey) = DeriveBrainKeys(masterKey, brainId);
        Span<byte> chunkKeyAndNonce = stackalloc byte[Aead.KeySize + Aead.NonceSize];
        try
        {
            var contextBytes = Encoding.UTF8.GetBytes(BuildAeadContext(brainId, shardIndex));
            var syntheticSalt = ComputeSyntheticSalt(macKey, contextBytes, plaintext);
            DeriveChunkKeyAndNonce(encKey, syntheticSalt, brainId, chunkKeyAndNonce);
            var frame = new byte[Overhead + plaintext.Length];
            frame[0] = ShardFrameVersion;
            syntheticSalt.CopyTo(frame.AsSpan(1, SyntheticSaltSize));
            Aead.Encrypt(chunkKeyAndNonce[..Aead.KeySize], chunkKeyAndNonce[Aead.KeySize..], plaintext, frame.AsSpan(HeaderSize, plaintext.Length), frame.AsSpan(HeaderSize + plaintext.Length, Aead.TagSize), contextBytes);
            return (ShardCid.Compute(frame), frame);
        }
        finally { ZeroKeys(macKey, encKey, chunkKeyAndNonce); }
    }

    public static byte[] OpenShard(ReadOnlySpan<byte> masterKey, BrainId brainId, long shardIndex, ShardCid expectedCid, ReadOnlySpan<byte> ciphertext)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(shardIndex);
        var actualCid = ShardCid.Compute(ciphertext);
        if (actualCid != expectedCid) { throw new CryptographicException($"Shard CID mismatch: expected '{expectedCid}', computed '{actualCid}'."); }
        if (ciphertext.Length < Overhead || ciphertext[0] != ShardFrameVersion) { throw new CryptographicException("Malformed or unsupported encrypted Mesh shard frame."); }
        var (macKey, encKey) = DeriveBrainKeys(masterKey, brainId);
        Span<byte> chunkKeyAndNonce = stackalloc byte[Aead.KeySize + Aead.NonceSize];
        try
        {
            var syntheticSalt = ciphertext.Slice(1, SyntheticSaltSize);
            var contextBytes = Encoding.UTF8.GetBytes(BuildAeadContext(brainId, shardIndex));
            DeriveChunkKeyAndNonce(encKey, syntheticSalt, brainId, chunkKeyAndNonce);
            var plaintext = new byte[ciphertext.Length - Overhead];
            Aead.Decrypt(chunkKeyAndNonce[..Aead.KeySize], chunkKeyAndNonce[Aead.KeySize..], ciphertext.Slice(HeaderSize, plaintext.Length), ciphertext[^Aead.TagSize..], plaintext, contextBytes);
            if (!CryptographicOperations.FixedTimeEquals(syntheticSalt, ComputeSyntheticSalt(macKey, contextBytes, plaintext)))
            {
                CryptographicOperations.ZeroMemory(plaintext);
                throw new CryptographicException("Encrypted shard failed key-committing synthetic salt verification.");
            }
            return plaintext;
        }
        finally { ZeroKeys(macKey, encKey, chunkKeyAndNonce); }
    }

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
        BrainId brainId, long sequence, IReadOnlyList<ShardCid> orderedShards, long totalCiphertextBytes, DateTimeOffset createdAtUtc, IBrainKeySigner signer, CancellationToken ct = default)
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

    public static bool VerifyManifest(EncryptedBrainManifest manifest, ReadOnlySpan<byte> expectedOwnerSigningSpki = default)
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
        catch (CryptographicException) { return false; }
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

    private static void DeriveChunkKeyAndNonce(byte[] encKey, ReadOnlySpan<byte> salt, BrainId brainId, Span<byte> destination)
        => HKDF.DeriveKey(HashAlgorithmName.SHA256, encKey, destination, salt: salt, info: Encoding.UTF8.GetBytes(HkdfChunkPrefix + brainId.Value));

    private static void ZeroKeys(byte[] macKey, byte[] encKey, Span<byte> chunkKeyAndNonce)
    {
        CryptographicOperations.ZeroMemory(macKey);
        CryptographicOperations.ZeroMemory(encKey);
        CryptographicOperations.ZeroMemory(chunkKeyAndNonce);
    }

    private static byte[] ComputeSyntheticSalt(byte[] macKey, byte[] contextBytes, ReadOnlySpan<byte> plaintext)
    {
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, macKey);
        Span<byte> lenPrefix = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenPrefix, contextBytes.Length);
        hmac.AppendData(lenPrefix);
        hmac.AppendData(contextBytes);
        hmac.AppendData(plaintext);
        return hmac.GetHashAndReset();
    }

    private static string BuildAeadContext(BrainId brainId, long shardIndex) => $"mesh-shard:{brainId.Value}:{shardIndex}";
}
