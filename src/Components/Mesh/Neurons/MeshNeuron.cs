using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.State;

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
internal sealed class MeshNeuron : Neuron<MeshNeuronState>, IMesh
{
    public Task<MeshStatusSnapshot> Status()
        => Task.FromResult(ToSnapshot(State));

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
        return ToSnapshot(next);
    }

    public async Task<long> BumpRevocationEpoch()
    {
        RequireOwnerOrModule();
        var next = State with { RevocationEpoch = State.RevocationEpoch + 1 };
        await Save(next, new MeshPeerRevoked("*", next.RevocationEpoch));
        return next.RevocationEpoch;
    }

    public async Task RecordReplication(long sequence)
    {
        RequireOwnerOrModule();
        if (sequence > State.LastReplicatedSequence)
        {
            var next = State with { LastReplicatedSequence = sequence };
            await Save(next, new MeshBrainReplicated("self", sequence, 0, 0));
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

        if (!caller.IsOwnerPresent)
        {
            throw new UnauthorizedAccessException("Only the present brain owner may mutate Mesh peer trust or revocation epochs.");
        }
    }

    private static MeshStatusSnapshot ToSnapshot(MeshNeuronState state)
        => new(state.RevocationEpoch, state.Peers, state.LastReplicatedSequence);
}
