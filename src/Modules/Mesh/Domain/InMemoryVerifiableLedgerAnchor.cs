using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Mesh.Domain;

public sealed record LedgerAnchorReceipt(
    string ScopeId,
    string CommitCidHex,
    long Epoch,
    string AnchorTransactionId,
    DateTimeOffset AnchoredAtUtc);

public sealed class InMemoryVerifiableLedgerAnchor : IntoChat.OS.Host.Strategies.ILedgerAnchorStrategy
{
    private readonly ConcurrentDictionary<string, (string CommitCid, long Epoch, DateTimeOffset AnchoredAt)> _anchors = new(StringComparer.Ordinal);

    public string LedgerId => "sovereign-merkle-anchor-v1";

    public async ValueTask<string> AnchorMerkleRootAsync(
        string brainId, string commitCid, ReadOnlyMemory<byte> merkleRoot32, ReadOnlyMemory<byte> ownerP256Signature, CancellationToken ct = default)
    {
        _ = merkleRoot32;
        _ = ownerP256Signature;
        var current = await GetLatestAnchorAsync(brainId, ct).ConfigureAwait(false);
        var nextEpoch = (current?.Epoch ?? 0) + 1;
        var receipt = await AnchorCommitRootAsync(brainId, commitCid, nextEpoch, ct).ConfigureAwait(false);
        return receipt.AnchorTransactionId;
    }

    public ValueTask<LedgerAnchorReceipt> AnchorCommitRootAsync(
        string scopeId, string commitCidHex, long epoch, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopeId);
        ArgumentException.ThrowIfNullOrWhiteSpace(commitCidHex);
        ct.ThrowIfCancellationRequested();

        var now = DateTimeOffset.UtcNow;
        _ = _anchors.AddOrUpdate(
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
        if (!_anchors.TryGetValue(scopeId, out var entry)) { return ValueTask.FromResult<LedgerAnchorReceipt?>(null); }
        var txId = "anchor:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{scopeId}:{entry.Epoch}:{entry.CommitCid}")))[..16];
        return ValueTask.FromResult<LedgerAnchorReceipt?>(new LedgerAnchorReceipt(scopeId, entry.CommitCid, entry.Epoch, txId, entry.AnchoredAt));
    }
}
