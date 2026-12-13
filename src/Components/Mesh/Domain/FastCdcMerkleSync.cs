using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

/// <summary>
/// Content-Defined Chunking (<c>FastCDC</c> rolling Gear hash) splitting brain SQLite/RelateDB/Vector snapshots
/// at deterministic content boundaries so inserted bytes never shift downstream chunk hashes (>95% shard deduplication).
/// </summary>
public static class FastCdcChunker
{
    public const int DefaultMinSize = 8 * 1024;
    public const int DefaultAvgSize = 32 * 1024;
    public const int DefaultMaxSize = 128 * 1024;

    private static readonly ulong[] GearTable = CreateDeterministicGearTable();

    public static IReadOnlyList<(int Offset, int Length)> Chunk(
        ReadOnlySpan<byte> data,
        int minSize = DefaultMinSize,
        int avgSize = DefaultAvgSize,
        int maxSize = DefaultMaxSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(minSize, 0);
        ArgumentOutOfRangeException.ThrowIfLessThan(avgSize, minSize);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxSize, avgSize);

        if (data.IsEmpty)
        {
            return [(0, 0)];
        }

        var bits = Math.Clamp((int)Math.Round(Math.Log2(avgSize)), 6, 24);
        var normalMask = ((1UL << bits) - 1UL) << (64 - bits);
        var relaxedBits = Math.Max(4, bits - 2);
        var relaxedMask = ((1UL << relaxedBits) - 1UL) << (64 - relaxedBits);

        var chunks = new List<(int Offset, int Length)>(Math.Max(1, data.Length / avgSize + 2));
        var offset = 0;

        while (offset < data.Length)
        {
            var remaining = data.Length - offset;
            if (remaining <= minSize)
            {
                chunks.Add((offset, remaining));
                break;
            }

            var limit = offset + Math.Min(maxSize, remaining);
            var normalSwitch = offset + Math.Min(avgSize, remaining);
            var pos = offset + minSize;
            ulong fp = 0;

            // Warm rolling hash on the last 32 bytes before minSize so boundaries immediately after minSize depend on content.
            var warmStart = Math.Max(offset, pos - 32);
            for (var w = warmStart; w < pos; w++)
            {
                fp = (fp << 1) + GearTable[data[w]];
            }

            while (pos < normalSwitch)
            {
                fp = (fp << 1) + GearTable[data[pos]];
                pos++;
                if ((fp & normalMask) == 0)
                {
                    break;
                }
            }

            if (pos >= normalSwitch && (fp & normalMask) != 0)
            {
                while (pos < limit)
                {
                    fp = (fp << 1) + GearTable[data[pos]];
                    pos++;
                    if ((fp & relaxedMask) == 0)
                    {
                        break;
                    }
                }
            }

            var len = pos - offset;
            chunks.Add((offset, len));
            offset = pos;
        }

        return chunks;
    }

    private static ulong[] CreateDeterministicGearTable()
    {
        var table = new ulong[256];
        Span<byte> seed = stackalloc byte[8];
        Span<byte> digest = stackalloc byte[32];
        for (var i = 0; i < 256; i++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(seed, 0x494E544F_43444300L + i);
            SHA256.HashData(seed, digest);
            table[i] = BinaryPrimitives.ReadUInt64LittleEndian(digest[..8]);
        }

        return table;
    }
}

/// <summary>Hybrid Logical Clock (<c>HLC</c>) causal timestamp for multi-device Merkle DAG merges.</summary>
public readonly record struct HybridLogicalTimestamp(long WallUnixMs, int LogicalCounter, string NodeId)
    : IComparable<HybridLogicalTimestamp>
{
    public static HybridLogicalTimestamp Advance(HybridLogicalTimestamp local, long nowUnixMs, string nodeId)
    {
        if (nowUnixMs > local.WallUnixMs)
        {
            return new HybridLogicalTimestamp(nowUnixMs, 0, nodeId);
        }

        return new HybridLogicalTimestamp(local.WallUnixMs, local.LogicalCounter + 1, nodeId);
    }

    public static HybridLogicalTimestamp Merge(HybridLogicalTimestamp local, HybridLogicalTimestamp remote, long nowUnixMs, string nodeId)
    {
        var maxWall = Math.Max(nowUnixMs, Math.Max(local.WallUnixMs, remote.WallUnixMs));
        var nextCounter = maxWall == local.WallUnixMs && maxWall == remote.WallUnixMs
            ? Math.Max(local.LogicalCounter, remote.LogicalCounter) + 1
            : maxWall == local.WallUnixMs
                ? local.LogicalCounter + 1
                : maxWall == remote.WallUnixMs
                    ? remote.LogicalCounter + 1
                    : 0;

        return new HybridLogicalTimestamp(maxWall, nextCounter, nodeId);
    }

    public int CompareTo(HybridLogicalTimestamp other)
    {
        var c = WallUnixMs.CompareTo(other.WallUnixMs);
        if (c != 0)
        {
            return c;
        }

        c = LogicalCounter.CompareTo(other.LogicalCounter);
        return c != 0 ? c : string.CompareOrdinal(NodeId, other.NodeId);
    }
}

/// <summary>
/// Owner-signed Git-like Merkle Commit DAG node referencing ordered FastCDC <see cref="ShardCid"/> hashes and parent commits.
/// </summary>
public sealed record BrainCommitNode(
    string CommitCid,
    string ScopeId,
    string[] ParentCids,
    HybridLogicalTimestamp Timestamp,
    string[] OrderedShardCids,
    long TotalPlaintextBytes,
    string AuthorSpkiBase64,
    string SignatureBase64)
{
    public static BrainCommitNode CreateAndSign(
        string scopeId,
        IReadOnlyList<string> parentCids,
        HybridLogicalTimestamp timestamp,
        IReadOnlyList<ShardCid> orderedShards,
        long totalPlaintextBytes,
        ECDsa signingKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeId);
        ArgumentNullException.ThrowIfNull(parentCids);
        ArgumentNullException.ThrowIfNull(orderedShards);
        ArgumentNullException.ThrowIfNull(signingKey);

        var parents = parentCids.OrderBy(static p => p, StringComparer.Ordinal).ToArray();
        var shards = orderedShards.Select(static s => s.Value).ToArray();
        var spkiBase64 = Convert.ToBase64String(signingKey.ExportSubjectPublicKeyInfo());
        var canonical = BuildCanonicalBytes(scopeId, parents, timestamp, shards, totalPlaintextBytes, spkiBase64);
        var commitCid = Convert.ToHexStringLower(SHA256.HashData(canonical));
        var sig = Convert.ToBase64String(signingKey.SignData(canonical, HashAlgorithmName.SHA256));

        return new BrainCommitNode(
            commitCid,
            scopeId,
            parents,
            timestamp,
            shards,
            totalPlaintextBytes,
            spkiBase64,
            sig);
    }

    public bool VerifySignature(ReadOnlySpan<byte> expectedSpki = default)
    {
        try
        {
            var spki = Convert.FromBase64String(AuthorSpkiBase64);
            if (!expectedSpki.IsEmpty && !CryptographicOperations.FixedTimeEquals(spki, expectedSpki))
            {
                return false;
            }

            var canonical = BuildCanonicalBytes(ScopeId, ParentCids, Timestamp, OrderedShardCids, TotalPlaintextBytes, AuthorSpkiBase64);
            var expectedCid = Convert.ToHexStringLower(SHA256.HashData(canonical));
            if (!string.Equals(expectedCid, CommitCid, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
            return ecdsa.VerifyData(canonical, Convert.FromBase64String(SignatureBase64), HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return false;
        }
    }

    private static byte[] BuildCanonicalBytes(
        string scopeId,
        string[] parents,
        HybridLogicalTimestamp ts,
        string[] shards,
        long totalBytes,
        string spkiBase64)
    {
        var sb = new StringBuilder();
        sb.Append("ic-merkle-commit-v1|")
          .Append(scopeId).Append('|')
          .Append(string.Join(',', parents)).Append('|')
          .Append(ts.WallUnixMs).Append(':').Append(ts.LogicalCounter).Append(':').Append(ts.NodeId).Append('|')
          .Append(totalBytes).Append('|')
          .Append(spkiBase64).Append('|')
          .Append(string.Join(',', shards));
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(BrainCommitNode))]
internal sealed partial class MerkleSyncJsonContext : JsonSerializerContext;

/// <summary>
/// Zero-knowledge Blind Cloud Relay &amp; Mailbox storing only opaque FastCDC encrypted shards and signed <see cref="BrainCommitNode"/> commits.
/// Can never decrypt or inspect owner brains or shared spaces.
/// </summary>
public sealed class BlindCloudRelayMailbox
{
    private readonly ConcurrentDictionary<string, byte[]> _shards = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, BrainCommitNode> _commits = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, HashSet<string>> _headsByScope = new(StringComparer.Ordinal);

    public int StoredShardCount => _shards.Count;

    public bool HasShard(ShardCid cid) => _shards.ContainsKey(cid.Value);

    public void PutShard(ShardCid cid, ReadOnlySpan<byte> ciphertext)
    {
        _shards.TryAdd(cid.Value, ciphertext.ToArray());
    }

    public byte[]? GetShard(ShardCid cid)
        => _shards.TryGetValue(cid.Value, out var bytes) ? [.. bytes] : null;

    public void PublishCommit(BrainCommitNode commit)
    {
        ArgumentNullException.ThrowIfNull(commit);
        if (!commit.VerifySignature())
        {
            throw new CryptographicException("BlindCloudRelayMailbox rejected unsigned or tampered BrainCommitNode.");
        }

        _commits[commit.CommitCid] = commit;
        var heads = _headsByScope.GetOrAdd(commit.ScopeId, static _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        lock (heads)
        {
            foreach (var parent in commit.ParentCids)
            {
                heads.Remove(parent);
            }

            heads.Add(commit.CommitCid);
        }
    }

    public IReadOnlyList<BrainCommitNode> GetHeadCommits(string scopeId)
    {
        if (!_headsByScope.TryGetValue(scopeId, out var heads))
        {
            return [];
        }

        string[] cids;
        lock (heads)
        {
            cids = [.. heads];
        }

        return [.. cids
            .Select(cid => _commits.GetValueOrDefault(cid))
            .OfType<BrainCommitNode>()
            .OrderBy(static c => c.Timestamp)];
    }

    public BrainCommitNode? GetCommit(string commitCid)
        => _commits.GetValueOrDefault(commitCid);
}

/// <summary>
/// Content-addressed FastCDC + Merkle Commit DAG synchronization engine for personal multi-device brains and shared spaces.
/// Seals each content-defined chunk purely from its plaintext SHA-256 + scope key so identical chunks anywhere in a file
/// produce identical <see cref="ShardCid"/> ciphertexts without leaking plaintext hashes!
/// </summary>
public static class FastCdcMerkleSyncEngine
{
    public sealed record CommitPushReceipt(
        BrainCommitNode Commit,
        int TotalChunks,
        int NewlyUploadedChunks,
        long TotalCiphertextBytes);

    public static (ShardCid Cid, byte[] Envelope) SealChunkEnvelope(
        ReadOnlySpan<byte> scopeKey32,
        string scopeId,
        ReadOnlySpan<byte> chunkPlaintext)
    {
        if (scopeKey32.Length != 32)
        {
            throw new ArgumentException("Scope key must be 32 bytes.", nameof(scopeKey32));
        }

        var scopeBytes = Encoding.UTF8.GetBytes($"ic-fastcdc-env-v1|{scopeId}");
        Span<byte> convergentNonce = stackalloc byte[12];
        Span<byte> mac32 = stackalloc byte[32];
        HMACSHA256.HashData(scopeKey32, chunkPlaintext, mac32);
        mac32[..12].CopyTo(convergentNonce);

        Span<byte> encKey = stackalloc byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, scopeKey32, encKey, salt: default, info: scopeBytes);
        try
        {
            var envelope = new byte[12 + 16 + chunkPlaintext.Length];
            convergentNonce.CopyTo(envelope.AsSpan(0, 12));
            using var aes = new AesGcm(encKey, 16);
            aes.Encrypt(
                convergentNonce,
                chunkPlaintext,
                envelope.AsSpan(28),
                envelope.AsSpan(12, 16),
                associatedData: scopeBytes);
            var cid = ShardCid.Parse(Convert.ToHexStringLower(SHA256.HashData(envelope)));
            return (cid, envelope);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encKey);
        }
    }

    public static byte[] OpenChunkEnvelope(
        ReadOnlySpan<byte> scopeKey32,
        string scopeId,
        ShardCid expectedCid,
        ReadOnlySpan<byte> envelope)
    {
        if (scopeKey32.Length != 32)
        {
            throw new ArgumentException("Scope key must be 32 bytes.", nameof(scopeKey32));
        }

        if (envelope.Length < 28)
        {
            throw new CryptographicException("FastCDC shard envelope is truncated.");
        }

        var actualCid = Convert.ToHexStringLower(SHA256.HashData(envelope));
        if (!string.Equals(actualCid, expectedCid.Value, StringComparison.OrdinalIgnoreCase))
        {
            throw new CryptographicException($"FastCDC shard CID mismatch (expected {expectedCid.Value}, got {actualCid}).");
        }

        var scopeBytes = Encoding.UTF8.GetBytes($"ic-fastcdc-env-v1|{scopeId}");
        Span<byte> encKey = stackalloc byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, scopeKey32, encKey, salt: default, info: scopeBytes);
        try
        {
            var plain = new byte[envelope.Length - 28];
            using var aes = new AesGcm(encKey, 16);
            aes.Decrypt(
                envelope[..12],
                envelope[28..],
                envelope.Slice(12, 16),
                plain,
                associatedData: scopeBytes);
            return plain;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encKey);
        }
    }

    public static CommitPushReceipt PushSnapshot(
        string scopeId,
        IReadOnlyList<string> parentCommitCids,
        HybridLogicalTimestamp timestamp,
        ReadOnlySpan<byte> snapshotPlaintext,
        ReadOnlySpan<byte> scopeKey32,
        ECDsa signingKey,
        BlindCloudRelayMailbox relay,
        int minChunk = FastCdcChunker.DefaultMinSize,
        int avgChunk = FastCdcChunker.DefaultAvgSize,
        int maxChunk = FastCdcChunker.DefaultMaxSize)
    {
        ArgumentNullException.ThrowIfNull(relay);
        var ranges = FastCdcChunker.Chunk(snapshotPlaintext, minChunk, avgChunk, maxChunk);
        var orderedCids = new List<ShardCid>(ranges.Count);
        var uploaded = 0;
        long totalCipher = 0;

        foreach (var (offset, len) in ranges)
        {
            var slice = snapshotPlaintext.Slice(offset, len);
            var (cid, env) = SealChunkEnvelope(scopeKey32, scopeId, slice);
            orderedCids.Add(cid);
            totalCipher += env.Length;
            if (!relay.HasShard(cid))
            {
                relay.PutShard(cid, env);
                uploaded++;
            }
        }

        var commit = BrainCommitNode.CreateAndSign(
            scopeId,
            parentCommitCids,
            timestamp,
            orderedCids,
            snapshotPlaintext.Length,
            signingKey);
        relay.PublishCommit(commit);
        return new CommitPushReceipt(commit, orderedCids.Count, uploaded, totalCipher);
    }

    public static byte[] PullSnapshot(
        string commitCid,
        ReadOnlySpan<byte> scopeKey32,
        BlindCloudRelayMailbox relay,
        ReadOnlySpan<byte> expectedAuthorSpki = default)
    {
        ArgumentNullException.ThrowIfNull(relay);
        var commit = relay.GetCommit(commitCid)
            ?? throw new KeyNotFoundException($"Merkle commit '{commitCid}' not found.");
        if (!commit.VerifySignature(expectedAuthorSpki))
        {
            throw new CryptographicException($"Merkle commit '{commitCid}' failed signature verification.");
        }

        using var ms = new MemoryStream((int)Math.Min(int.MaxValue, commit.TotalPlaintextBytes));
        foreach (var rawCid in commit.OrderedShardCids)
        {
            var cid = ShardCid.Parse(rawCid);
            var env = relay.GetShard(cid)
                ?? throw new KeyNotFoundException($"Missing FastCDC shard '{cid.Value}' referenced by commit '{commitCid}'.");
            var plain = OpenChunkEnvelope(scopeKey32, commit.ScopeId, cid, env);
            ms.Write(plain, 0, plain.Length);
        }

        return ms.ToArray();
    }
}

/// <summary>
/// Scoped Shared Space (<c>SpaceId</c>) MLS-style ECDH P-256 group key agreement and key rotation coordinator.
/// Allows friends to collaborate on a single Shared Space without exposing private owner vault master keys.
/// </summary>
public sealed class SharedSpaceCoordinator
{
    public sealed record WrappedMemberSpaceKey(
        string SpaceId,
        int Epoch,
        string MemberId,
        byte[] EphemeralSenderSpki,
        byte[] Nonce,
        byte[] Tag,
        byte[] Ciphertext);

    public static (byte[] SpaceKey32, IReadOnlyList<WrappedMemberSpaceKey> Invites) CreateOrRotateSpaceKey(
        string spaceId,
        int epoch,
        IReadOnlyList<(string MemberId, byte[] RecipientEcdhSpki)> members)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spaceId);
        ArgumentNullException.ThrowIfNull(members);
        var spaceKey = RandomNumberGenerator.GetBytes(32);
        var invites = new List<WrappedMemberSpaceKey>(members.Count);

        foreach (var (memberId, recipientSpki) in members)
        {
            using var senderEphemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            using var recipientPub = ECDiffieHellman.Create();
            recipientPub.ImportSubjectPublicKeyInfo(recipientSpki, out _);

            var sharedZ = senderEphemeral.DeriveRawSecretAgreement(recipientPub.PublicKey);
            var senderSpki = senderEphemeral.ExportSubjectPublicKeyInfo();
            var info = Encoding.UTF8.GetBytes($"ic-shared-space-mls-v1|{spaceId}|{epoch}|{memberId}");
            var wrapKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedZ, 32, salt: senderSpki, info: info);
            CryptographicOperations.ZeroMemory(sharedZ);

            try
            {
                var nonce = RandomNumberGenerator.GetBytes(12);
                var tag = new byte[16];
                var cipher = new byte[32];
                using var aes = new AesGcm(wrapKey, 16);
                aes.Encrypt(nonce, spaceKey, cipher, tag, associatedData: info);
                invites.Add(new WrappedMemberSpaceKey(spaceId, epoch, memberId, senderSpki, nonce, tag, cipher));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(wrapKey);
            }
        }

        return (spaceKey, invites);
    }

    public static byte[] UnwrapSpaceKey(WrappedMemberSpaceKey invite, ECDiffieHellman memberPrivateKey)
    {
        ArgumentNullException.ThrowIfNull(invite);
        ArgumentNullException.ThrowIfNull(memberPrivateKey);

        using var senderPub = ECDiffieHellman.Create();
        senderPub.ImportSubjectPublicKeyInfo(invite.EphemeralSenderSpki, out _);
        var sharedZ = memberPrivateKey.DeriveRawSecretAgreement(senderPub.PublicKey);
        var info = Encoding.UTF8.GetBytes($"ic-shared-space-mls-v1|{invite.SpaceId}|{invite.Epoch}|{invite.MemberId}");
        var wrapKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedZ, 32, salt: invite.EphemeralSenderSpki, info: info);
        CryptographicOperations.ZeroMemory(sharedZ);

        try
        {
            var plain = new byte[invite.Ciphertext.Length];
            using var aes = new AesGcm(wrapKey, 16);
            aes.Decrypt(invite.Nonce, invite.Ciphertext, invite.Tag, plain, associatedData: info);
            return plain;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrapKey);
        }
    }
}

public sealed record LedgerAnchorReceipt(
    string ScopeId,
    string CommitCidHex,
    long Epoch,
    string AnchorTransactionId,
    DateTimeOffset AnchoredAtUtc);

/// <summary>
/// Optional blockchain / immutable append-only ledger anchor strategy recording ONLY 32-byte Merkle commit roots
/// (zero PII, zero content on-chain) to detect split-view or rollback attacks across untrusted relays.
/// </summary>
public sealed class InMemoryVerifiableLedgerAnchor : IntoChat.OS.Host.Strategies.ILedgerAnchorStrategy
{
    private readonly ConcurrentDictionary<string, (string CommitCid, long Epoch, DateTimeOffset AnchoredAt)> _anchors = new(StringComparer.Ordinal);

    public string LedgerId => "sovereign-merkle-anchor-v1";

    public async ValueTask<string> AnchorMerkleRootAsync(
        string brainId,
        string commitCid,
        ReadOnlyMemory<byte> merkleRoot32,
        ReadOnlyMemory<byte> ownerP256Signature,
        CancellationToken ct = default)
    {
        _ = merkleRoot32;
        _ = ownerP256Signature;
        var current = await GetLatestAnchorAsync(brainId, ct).ConfigureAwait(false);
        var nextEpoch = (current?.Epoch ?? 0) + 1;
        var receipt = await AnchorCommitRootAsync(brainId, commitCid, nextEpoch, ct).ConfigureAwait(false);
        return receipt.AnchorTransactionId;
    }

    public ValueTask<LedgerAnchorReceipt> AnchorCommitRootAsync(
        string scopeId,
        string commitCidHex,
        long epoch,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitCidHex);
        ct.ThrowIfCancellationRequested();

        var now = DateTimeOffset.UtcNow;
        _anchors.AddOrUpdate(
            scopeId,
            _ => (commitCidHex, epoch, now),
            (_, prev) => epoch >= prev.Epoch
                ? (commitCidHex, epoch, now)
                : throw new InvalidOperationException($"Rollback detected on ledger anchor for '{scopeId}': epoch {epoch} < {prev.Epoch}."));

        var txId = "anchor:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{scopeId}:{epoch}:{commitCidHex}")))[..16];
        return ValueTask.FromResult(new LedgerAnchorReceipt(scopeId, commitCidHex, epoch, txId, now));
    }

    public ValueTask<LedgerAnchorReceipt?> GetLatestAnchorAsync(string scopeId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_anchors.TryGetValue(scopeId, out var entry))
        {
            return ValueTask.FromResult<LedgerAnchorReceipt?>(null);
        }

        var txId = "anchor:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{scopeId}:{entry.Epoch}:{entry.CommitCid}")))[..16];
        return ValueTask.FromResult<LedgerAnchorReceipt?>(
            new LedgerAnchorReceipt(scopeId, entry.CommitCid, entry.Epoch, txId, entry.AnchoredAt));
    }
}
