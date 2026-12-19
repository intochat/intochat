using System.Collections.Concurrent;
using System.Security.Cryptography;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

public sealed class BlindCloudRelayMailbox
{
    private readonly ConcurrentDictionary<string, byte[]> _shards = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, BrainCommitNode> _commits = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, HashSet<string>> _headsByScope = new(StringComparer.Ordinal);

    public int StoredShardCount => _shards.Count;
    public bool HasShard(ShardCid cid) => _shards.ContainsKey(cid.Value);
    public void PutShard(ShardCid cid, ReadOnlySpan<byte> ciphertext) => _ = _shards.TryAdd(cid.Value, ciphertext.ToArray());
    public byte[]? GetShard(ShardCid cid) => _shards.TryGetValue(cid.Value, out var bytes) ? [.. bytes] : null;
    public BrainCommitNode? GetCommit(string commitCid) => _commits.GetValueOrDefault(commitCid);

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
            foreach (var parent in commit.ParentCids) { _ = heads.Remove(parent); }
            _ = heads.Add(commit.CommitCid);
        }
    }

    public IReadOnlyList<BrainCommitNode> GetHeadCommits(string scopeId)
    {
        if (!_headsByScope.TryGetValue(scopeId, out var heads)) { return []; }
        string[] cids;
        lock (heads) { cids = [.. heads]; }
        return [.. cids.Select(cid => _commits.GetValueOrDefault(cid)).OfType<BrainCommitNode>().OrderBy(static c => c.Timestamp)];
    }
}
