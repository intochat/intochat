using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

public static class FastCdcMerkleSyncEngine
{
    public sealed record CommitPushReceipt(BrainCommitNode Commit, int TotalChunks, int NewlyUploadedChunks, long TotalCiphertextBytes);

    public static (ShardCid Cid, byte[] Envelope) SealChunkEnvelope(
        ReadOnlySpan<byte> scopeKey32, string scopeId, ReadOnlySpan<byte> chunkPlaintext)
    {
        if (scopeKey32.Length != 32) { throw new ArgumentException("Scope key must be 32 bytes.", nameof(scopeKey32)); }
        var scopeBytes = Encoding.UTF8.GetBytes($"ic-fastcdc-env-v2|{scopeId}");
        Span<byte> rootKeys = stackalloc byte[64];
        Span<byte> syntheticSalt = stackalloc byte[32];
        Span<byte> chunkMaterial = stackalloc byte[44];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, scopeKey32, rootKeys, salt: default, info: scopeBytes);
            _ = HMACSHA256.HashData(rootKeys[..32], chunkPlaintext, syntheticSalt);
            HKDF.DeriveKey(HashAlgorithmName.SHA256, rootKeys[32..], chunkMaterial, salt: syntheticSalt, info: scopeBytes);
            var envelope = new byte[48 + chunkPlaintext.Length];
            syntheticSalt.CopyTo(envelope.AsSpan(0, 32));
            using var aes = new AesGcm(chunkMaterial[..32], 16);
            aes.Encrypt(chunkMaterial[32..], chunkPlaintext, envelope.AsSpan(48), envelope.AsSpan(32, 16), associatedData: scopeBytes);
            return (ShardCid.Parse(Convert.ToHexStringLower(SHA256.HashData(envelope))), envelope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rootKeys);
            CryptographicOperations.ZeroMemory(syntheticSalt);
            CryptographicOperations.ZeroMemory(chunkMaterial);
        }
    }

    public static byte[] OpenChunkEnvelope(
        ReadOnlySpan<byte> scopeKey32, string scopeId, ShardCid expectedCid, ReadOnlySpan<byte> envelope)
    {
        ValidateOpenInputs(scopeKey32, expectedCid, envelope);
        var scopeBytes = Encoding.UTF8.GetBytes($"ic-fastcdc-env-v2|{scopeId}");
        Span<byte> rootKeys = stackalloc byte[64];
        Span<byte> chunkMaterial = stackalloc byte[44];
        Span<byte> expectedSalt = stackalloc byte[32];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, scopeKey32, rootKeys, salt: default, info: scopeBytes);
            var syntheticSalt = envelope[..32];
            HKDF.DeriveKey(HashAlgorithmName.SHA256, rootKeys[32..], chunkMaterial, salt: syntheticSalt, info: scopeBytes);
            var plain = new byte[envelope.Length - 48];
            using var aes = new AesGcm(chunkMaterial[..32], 16);
            aes.Decrypt(chunkMaterial[32..], envelope[48..], envelope.Slice(32, 16), plain, associatedData: scopeBytes);
            _ = HMACSHA256.HashData(rootKeys[..32], plain, expectedSalt);
            if (!CryptographicOperations.FixedTimeEquals(syntheticSalt, expectedSalt))
            {
                CryptographicOperations.ZeroMemory(plain);
                throw new CryptographicException("FastCDC shard key-commitment check failed.");
            }
            return plain;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(rootKeys);
            CryptographicOperations.ZeroMemory(chunkMaterial);
            CryptographicOperations.ZeroMemory(expectedSalt);
        }
    }

    private static void ValidateOpenInputs(ReadOnlySpan<byte> scopeKey32, ShardCid expectedCid, ReadOnlySpan<byte> envelope)
    {
        if (scopeKey32.Length != 32) { throw new ArgumentException("Scope key must be 32 bytes.", nameof(scopeKey32)); }
        if (envelope.Length < 48) { throw new CryptographicException("FastCDC shard envelope is truncated."); }
        var actualCid = Convert.ToHexStringLower(SHA256.HashData(envelope));
        if (!string.Equals(actualCid, expectedCid.Value, StringComparison.OrdinalIgnoreCase))
        {
            throw new CryptographicException($"FastCDC shard CID mismatch (expected {expectedCid.Value}, got {actualCid}).");
        }
    }

    public static CommitPushReceipt PushSnapshot(
        string scopeId, IReadOnlyList<string> parentCommitCids, HybridLogicalTimestamp timestamp,
        ReadOnlySpan<byte> snapshotPlaintext, ReadOnlySpan<byte> scopeKey32, ECDsa signingKey, BlindCloudRelayMailbox relay,
        int minChunk = FastCdcChunker.DefaultMinSize, int avgChunk = FastCdcChunker.DefaultAvgSize, int maxChunk = FastCdcChunker.DefaultMaxSize)
    {
        ArgumentNullException.ThrowIfNull(relay);
        var ranges = FastCdcChunker.Chunk(snapshotPlaintext, minChunk, avgChunk, maxChunk);
        var orderedCids = new List<ShardCid>(ranges.Count);
        var uploaded = 0;
        long totalCipher = 0;
        foreach (var (offset, len) in ranges)
        {
            var (cid, env) = SealChunkEnvelope(scopeKey32, scopeId, snapshotPlaintext.Slice(offset, len));
            orderedCids.Add(cid);
            totalCipher += env.Length;
            if (!relay.HasShard(cid)) { relay.PutShard(cid, env); uploaded++; }
        }

        var commit = BrainCommitNode.CreateAndSign(scopeId, parentCommitCids, timestamp, orderedCids, snapshotPlaintext.Length, signingKey);
        relay.PublishCommit(commit);
        return new CommitPushReceipt(commit, orderedCids.Count, uploaded, totalCipher);
    }

    public static byte[] PullSnapshot(
        string commitCid, ReadOnlySpan<byte> scopeKey32, BlindCloudRelayMailbox relay, ReadOnlySpan<byte> expectedAuthorSpki = default)
    {
        ArgumentNullException.ThrowIfNull(relay);
        var commit = relay.GetCommit(commitCid) ?? throw new KeyNotFoundException($"Merkle commit '{commitCid}' not found.");
        if (!commit.VerifySignature(expectedAuthorSpki)) { throw new CryptographicException($"Merkle commit '{commitCid}' failed signature verification."); }

        using var ms = new MemoryStream((int)Math.Min(int.MaxValue, commit.TotalPlaintextBytes));
        foreach (var rawCid in commit.OrderedShardCids)
        {
            var cid = ShardCid.Parse(rawCid);
            var env = relay.GetShard(cid) ?? throw new KeyNotFoundException($"Missing FastCDC shard '{cid.Value}' referenced by commit '{commitCid}'.");
            var plain = OpenChunkEnvelope(scopeKey32, commit.ScopeId, cid, env);
            ms.Write(plain, 0, plain.Length);
        }

        return ms.ToArray();
    }
}
