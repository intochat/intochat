namespace IntoChat.OS.Contracts.Release;

// Frozen cloud seam for multi-device sync (WP-5: Merkle Commit DAG + FastCDC + Blind Cloud Relay).
// Contracts only on this branch: the cloud repository adds the Azure Blob / Mesh `sync` module that implements
// ISyncReplica in its own pull request. Privacy invariant: every envelope is client-sealed
// (AEAD with the brain's owner/master-derived keys or MLS group keys for shared spaces), content-addressed by
// CasHash, and the cloud / blind relay holds no plaintext master keys and cannot open Ciphertext. Skills travel
// as sealed ExperienceBundle envelopes, memories as sealed MemorySnapshot/PortableBrainSnapshot envelopes, and
// secret sync as client-sealed secret envelopes or brokered token grants, never plaintext.
public interface ISyncReplica
{
    Task<SyncManifest> ManifestAsync(DigitalBrain.BrainId brainId, string deviceId, string? sinceCursor = null, CancellationToken cancellationToken = default);

    Task<SyncPushResult> PushAsync(DigitalBrain.BrainId brainId, string deviceId, SyncPushBatch batch, CancellationToken cancellationToken = default);

    Task<SyncPullResult> PullAsync(DigitalBrain.BrainId brainId, string deviceId, string? cursor = null, CancellationToken cancellationToken = default);
}

// One content-addressed, client-sealed unit of the Merkle commit DAG.
public sealed record SyncEnvelope(
    string CasHash,
    string Kind,
    string? ParentCommitCid,
    byte[] Ciphertext,
    string KeyId,
    long Hlc);

// The replica's view of a brain at a cursor; the DAG heads and the latest cursor the replica may resume from.
public sealed record SyncManifest(
    string BrainId,
    string DeviceId,
    string Cursor,
    IReadOnlyList<string> HeadCommitCids,
    long LogicalClock,
    int PendingEnvelopeCount = 0);

public sealed record SyncPushBatch(
    string? BaseCursor,
    IReadOnlyList<SyncEnvelope> Envelopes);

public sealed record SyncPushResult(
    string Cursor,
    IReadOnlyList<string> AcceptedCasHashes,
    IReadOnlyList<string> RejectedCasHashes,
    string? ConflictCommitCid = null);

public sealed record SyncPullResult(
    string Cursor,
    IReadOnlyList<SyncEnvelope> Envelopes,
    bool HasMore = false);
