using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.Mesh.Domain;

namespace IntoChat.Mesh;

[ExportableState]
internal sealed record MeshNeuronState(
    long RevocationEpoch,
    long LastReplicatedSequence,
    MeshPeerTarget[] Peers)
{
    public MeshNeuronState() : this(0, 0, [])
    {
    }
}

[Neuron(MeshModule.ManifestName)]
internal sealed class MeshNeuron(DynamicMeshTrustStore? trustStore = null) : Neuron<MeshNeuronState>, IMesh
{
    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        SyncTrustStore(State);
        return Task.CompletedTask;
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
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Mesh peer EndpointUri must be an absolute https:// URI.", nameof(peer));
        }

        var nextPeers = State.Peers
            .Where(existing => !string.Equals(existing.PeerId, peer.PeerId, StringComparison.Ordinal))
            .Append(peer)
            .ToArray();
        var next = State with { Peers = nextPeers };
        await Save(next, new MeshPeerRegistered(peer.PeerId));
        SyncTrustStore(next);
        return ToSnapshot(next);
    }

    public async Task<MeshStatusSnapshot> RevokePeer(string peerId)
    {
        RequireOwnerOrModule();
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        var nextPeers = State.Peers
            .Where(existing => !string.Equals(existing.PeerId, peerId, StringComparison.Ordinal))
            .ToArray();
        if (nextPeers.Length == State.Peers.Length)
        {
            return ToSnapshot(State);
        }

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

    public async Task RecordReplication(long sequence)
    {
        RequireOwnerOrModule();
        if (sequence > State.LastReplicatedSequence)
        {
            var next = State with { LastReplicatedSequence = sequence };
            await Save(next, new MeshBrainReplicated("self", sequence, 0, 0));
            SyncTrustStore(next);
        }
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
        var caller = Context.Caller;
        if (caller is null)
        {
            throw new UnauthorizedAccessException("Mesh mutations require an authenticated owner or module caller.");
        }

        if (caller.Actor is Actor.Kernel or Actor.Module { Id: MeshModule.ManifestName })
        {
            return;
        }

        if (!caller.IsOwnerPresent || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Only the present brain owner may mutate Mesh peer trust or revocation epochs.");
        }
    }

    private static MeshStatusSnapshot ToSnapshot(MeshNeuronState state)
        => new(state.RevocationEpoch, state.Peers, state.LastReplicatedSequence);
}
