using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Mesh.Contracts;
using IntoChat.Software.Mesh.Runtime.Mesh.Domain;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Neurons;

[GenerateSerializer, Alias("mesh.neuron-state")]
internal sealed record MeshNeuronState(
    [property: Id(0)] long RevocationEpoch,
    [property: Id(1)] MeshPeerTarget[] Peers,
    [property: Id(2)] long LastReplicatedSequence = 0,
    [property: Id(3)] DeltaEnvelope[]? Deltas = null)
{
    public MeshNeuronState() : this(0, [], 0, null) { }
}


[GrainType(MeshSoftware.ManifestName)]
internal sealed partial class MeshDirectory(
    [PersistentState("mesh", "brain-state")] IPersistentState<MeshNeuronState> state,
    DynamicMeshTrustStore? trustStore = null,
    IOptions<MeshOptions>? options = null) : Neuron<MeshNeuronState>(state), IMesh
{
    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        SyncTrustStore(State);
    }

    public Task<MeshStatusSnapshot> Status()
    {
        SyncTrustStore(State);
        return Task.FromResult(ToSnapshot(State));
    }

    public async Task<MeshStatusSnapshot> RegisterPeer(MeshPeerTarget peer)
    {
        RequireOwnerOrModule();
        ArgumentNullException.ThrowIfNull(peer);
        ArgumentException.ThrowIfNullOrWhiteSpace(peer.PeerId);
        if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, "iroh", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Mesh peer EndpointUri must be an absolute https:// or iroh:// URI.", nameof(peer));
        }

        var nextPeers = State.Peers.Where(existing => !string.Equals(existing.PeerId, peer.PeerId, StringComparison.Ordinal)).Append(peer).ToArray();
        var next = State with { Peers = nextPeers };
        await Save(next, new MeshPeerRegistered(peer.PeerId));
        SyncTrustStore(next);
        return ToSnapshot(next);
    }

    public async Task<MeshStatusSnapshot> RevokePeer(string peerId)
    {
        RequireOwnerOrModule();
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        var nextPeers = State.Peers.Where(existing => !string.Equals(existing.PeerId, peerId, StringComparison.Ordinal)).ToArray();
        if (nextPeers.Length == State.Peers.Length) { return ToSnapshot(State); }

        var next = State with { RevocationEpoch = State.RevocationEpoch + 1, Peers = nextPeers };
        await Save(next, new MeshPeerRevoked(peerId, next.RevocationEpoch));
        SyncTrustStore(next);
        return ToSnapshot(next);
    }

    public async Task<long> BumpRevocationEpoch()
    {
        RequireOwnerOrModule();
        var next = State with { RevocationEpoch = State.RevocationEpoch + 1 };
        await Save(next, new MeshPeerRevoked("*", next.RevocationEpoch));
        SyncTrustStore(next);
        return next.RevocationEpoch;
    }

    public async Task<MeshStatusSnapshot> AppendDelta(DeltaEnvelope envelope)
    {
        RequireOwnerOrModule();
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(envelope.Sequence);
        ArgumentException.ThrowIfNullOrWhiteSpace(envelope.StreamKey);
        ArgumentNullException.ThrowIfNull(envelope.SealedPayload);

        if (envelope.RevocationEpoch < State.RevocationEpoch)
        {
            throw new InvalidOperationException(
                $"Delta envelope revocation epoch {envelope.RevocationEpoch} is stale (current epoch is {State.RevocationEpoch}).");
        }

        var existing = State.Deltas ?? [];
        if (existing.Any(delta => delta.Sequence == envelope.Sequence))
        {
            return ToSnapshot(State);
        }

        var maxRetained = Math.Max(16, options?.Value.MaxRetainedDeltas ?? 512);
        var nextDeltas = existing
            .Append(envelope)
            .OrderBy(static delta => delta.Sequence)
            .TakeLast(maxRetained)
            .ToArray();
        var nextLastSeq = Math.Max(State.LastReplicatedSequence, envelope.Sequence);
        var next = State with { LastReplicatedSequence = nextLastSeq, Deltas = nextDeltas };
        await Store(next);
        SyncTrustStore(next);
        return ToSnapshot(next);
    }

    public Task<DeltaEnvelope[]> PullDeltas(long afterSequence, int maxCount = 256)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterSequence);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);

        var deltas = (State.Deltas ?? [])
            .Where(delta => delta.Sequence > afterSequence)
            .OrderBy(static delta => delta.Sequence)
            .Take(maxCount)
            .ToArray();
        return Task.FromResult(deltas);
    }

    public async Task<MeshReplicationReport> ReplicateDeltas(DeltaEnvelope[] envelopes)
    {
        RequireOwnerOrModule();
        ArgumentNullException.ThrowIfNull(envelopes);

        var existing = State.Deltas ?? [];
        var merged = new List<DeltaEnvelope>(existing.Length + envelopes.Length);
        var seenSequences = new HashSet<long>();
        foreach (var delta in existing)
        {
            merged.Add(delta);
            seenSequences.Add(delta.Sequence);
        }

        var appliedCount = 0;
        var duplicateCount = 0;
        var rejectedStaleEpochCount = 0;
        var lastSeq = State.LastReplicatedSequence;
        var pendingLazyCas = new HashSet<string>(StringComparer.Ordinal);

        foreach (var envelope in envelopes)
        {
            ArgumentNullException.ThrowIfNull(envelope);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(envelope.Sequence);
            ArgumentException.ThrowIfNullOrWhiteSpace(envelope.StreamKey);
            ArgumentNullException.ThrowIfNull(envelope.SealedPayload);

            if (envelope.RevocationEpoch < State.RevocationEpoch)
            {
                rejectedStaleEpochCount++;
                continue;
            }

            if (!seenSequences.Add(envelope.Sequence))
            {
                duplicateCount++;
                continue;
            }

            merged.Add(envelope);
            appliedCount++;
            if (envelope.Sequence > lastSeq)
            {
                lastSeq = envelope.Sequence;
            }

            if (envelope.LazyCasCids is { Length: > 0 })
            {
                foreach (var cid in envelope.LazyCasCids)
                {
                    if (!string.IsNullOrWhiteSpace(cid))
                    {
                        pendingLazyCas.Add(cid);
                    }
                }
            }
        }

        if (appliedCount > 0)
        {
            var maxRetained = Math.Max(16, options?.Value.MaxRetainedDeltas ?? 512);
            merged.Sort(static (left, right) => left.Sequence.CompareTo(right.Sequence));
            var retained = merged.Count > maxRetained
                ? merged.Skip(merged.Count - maxRetained).ToArray()
                : merged.ToArray();
            var next = State with { LastReplicatedSequence = lastSeq, Deltas = retained };
            await Store(next);
            SyncTrustStore(next);
        }

        return new MeshReplicationReport(
            appliedCount,
            duplicateCount,
            rejectedStaleEpochCount,
            lastSeq,
            pendingLazyCas.OrderBy(static cid => cid, StringComparer.Ordinal).ToArray());
    }

    private void SyncTrustStore(MeshNeuronState state)
    {
        if (trustStore is not null && !Id.Brain.IsSystem && !string.IsNullOrWhiteSpace(Id.Brain.Value))
        {
            trustStore.UpdateMeshStateOnly(Id.Brain, ToSnapshot(state));
        }
    }

    private void RequireOwnerOrModule()
    {
        var caller = this.Caller ?? throw new UnauthorizedAccessException("Mesh mutations require an authenticated owner or module caller.");
        if (caller.Actor is Actor.Kernel or Actor.Module { Id: MeshSoftware.ManifestName }) { return; }
        if (!caller.IsOwnerPresent || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Only the present brain owner may mutate Mesh peer trust or revocation epochs.");
        }
    }

    private static MeshStatusSnapshot ToSnapshot(MeshNeuronState state) =>
        new(state.RevocationEpoch, state.Peers, state.LastReplicatedSequence);
}
