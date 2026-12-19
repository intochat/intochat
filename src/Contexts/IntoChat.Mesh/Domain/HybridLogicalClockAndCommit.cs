using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

public readonly record struct HybridLogicalTimestamp(long WallUnixMs, int LogicalCounter, string NodeId)
    : IComparable<HybridLogicalTimestamp>
{
    public static HybridLogicalTimestamp Advance(HybridLogicalTimestamp local, long nowUnixMs, string nodeId)
        => nowUnixMs > local.WallUnixMs
            ? new HybridLogicalTimestamp(nowUnixMs, 0, nodeId)
            : new HybridLogicalTimestamp(local.WallUnixMs, local.LogicalCounter + 1, nodeId);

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
        if (c != 0) { return c; }
        c = LogicalCounter.CompareTo(other.LogicalCounter);
        return c != 0 ? c : string.CompareOrdinal(NodeId, other.NodeId);
    }
}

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
        return new BrainCommitNode(commitCid, scopeId, parents, timestamp, shards, totalPlaintextBytes, spkiBase64, sig);
    }

    public bool VerifySignature(ReadOnlySpan<byte> expectedSpki = default)
    {
        try
        {
            var spki = Convert.FromBase64String(AuthorSpkiBase64);
            if (!expectedSpki.IsEmpty && !CryptographicOperations.FixedTimeEquals(spki, expectedSpki)) { return false; }

            var canonical = BuildCanonicalBytes(ScopeId, ParentCids, Timestamp, OrderedShardCids, TotalPlaintextBytes, AuthorSpkiBase64);
            var expectedCid = Convert.ToHexStringLower(SHA256.HashData(canonical));
            if (!string.Equals(expectedCid, CommitCid, StringComparison.OrdinalIgnoreCase)) { return false; }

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
        string scopeId, string[] parents, HybridLogicalTimestamp ts, string[] shards, long totalBytes, string spkiBase64)
    {
        var sb = new StringBuilder();
        _ = sb.Append("ic-merkle-commit-v1|").Append(scopeId).Append('|')
            .Append(string.Join(',', parents)).Append('|')
            .Append(ts.WallUnixMs).Append(':').Append(ts.LogicalCounter).Append(':').Append(ts.NodeId).Append('|')
            .Append(totalBytes).Append('|').Append(spkiBase64).Append('|').Append(string.Join(',', shards));
        return Encoding.UTF8.GetBytes(sb.ToString());
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(BrainCommitNode))]
internal sealed partial class MerkleSyncJsonContext : JsonSerializerContext;
