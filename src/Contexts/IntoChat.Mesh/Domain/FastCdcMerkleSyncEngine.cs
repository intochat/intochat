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
        var scopeBytes = Encoding.UTF8.GetBytes($"ic-fastcdc-env-v1|{scopeId}");
        Span<byte> convergentNonce = stackalloc byte[12];
        Span<byte> mac32 = stackalloc byte[32];
        _ = HMACSHA256.HashData(scopeKey32, chunkPlaintext, mac32);
        mac32[..12].CopyTo(convergentNonce);

        Span<byte> encKey = stackalloc byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, scopeKey32, encKey, salt: default, info: scopeBytes);
        try
        {
            var envelope = new byte[12 + 16 + chunkPlaintext.Length];
            convergentNonce.CopyTo(envelope.AsSpan(0, 12));
            using var aes = new AesGcm(encKey, 16);
            aes.Encrypt(convergentNonce, chunkPlaintext, envelope.AsSpan(28), envelope.AsSpan(12, 16), associatedData: scopeBytes);
            return (ShardCid.Parse(Convert.ToHexStringLower(SHA256.HashData(envelope))), envelope);
        }
        finally { CryptographicOperations.ZeroMemory(encKey); }
    }

    public static byte[] OpenChunkEnvelope(
        ReadOnlySpan<byte> scopeKey32, string scopeId, ShardCid expectedCid, ReadOnlySpan<byte> envelope)
    {
        ValidateOpenInputs(scopeKey32, expectedCid, envelope);
        var scopeBytes = Encoding.UTF8.GetBytes($"ic-fastcdc-env-v1|{scopeId}");
        Span<byte> encKey = stackalloc byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, scopeKey32, encKey, salt: default, info: scopeBytes);
        try
        {
            var plain = new byte[envelope.Length - 28];
            using var aes = new AesGcm(encKey, 16);
            aes.Decrypt(envelope[..12], envelope[28..], envelope.Slice(12, 16), plain, associatedData: scopeBytes);
            return plain;
        }
        finally { CryptographicOperations.ZeroMemory(encKey); }
    }

    private static void ValidateOpenInputs(ReadOnlySpan<byte> scopeKey32, ShardCid expectedCid, ReadOnlySpan<byte> envelope)
    {
        if (scopeKey32.Length != 32) { throw new ArgumentException("Scope key must be 32 bytes.", nameof(scopeKey32)); }
        if (envelope.Length < 28) { throw new CryptographicException("FastCDC shard envelope is truncated."); }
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
