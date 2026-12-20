using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.Mesh.Domain;
using IntoChat.Mesh.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.Mesh;

[ExportableState]
internal sealed record MeshNeuronState(
    long RevocationEpoch,
    long LastReplicatedSequence,
    MeshPeerTarget[] Peers,
    MeshSharedSkillCard[]? SharedSkills = null)
{
    public MeshNeuronState() : this(0, 0, [], []) { }
}

[Neuron(MeshModule.ManifestName)]
internal sealed partial class MeshNeuron(
    ILogger<MeshNeuron> logger,
    DynamicMeshTrustStore? trustStore = null,
    UserspaceWireGuardTunnelSupervisor? tunnelSupervisor = null,
    IEgress? egress = null,
    TimeProvider? clock = null) : Neuron<MeshNeuronState>, IMesh
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly ILogger _logger = logger;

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
        if (!Uri.TryCreate(peer.EndpointUri, UriKind.Absolute, out var uri) || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Mesh peer EndpointUri must be an absolute https:// URI.", nameof(peer));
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

    public Task<MeshSharedSkillCard[]> ListSharedSkills() => Task.FromResult(State.SharedSkills ?? []);

    public async Task<MeshSharedSkillReceipt> ShareSkillToPeer(string peerId, MeshSharedSkillCard card)
    {
        RequireOwnerOrModule();
        ArgumentException.ThrowIfNullOrWhiteSpace(peerId);
        ArgumentNullException.ThrowIfNull(card);
        var (normalizedCard, rawBundleBytes) = MeshSkillSharingService.ValidateSharedSkillCard(card);
        if (rawBundleBytes is null or { Length: 0 }) { throw new InvalidOperationException($"Cannot share skill '{normalizedCard.SkillId}' without a verifiable signed bundle payload."); }

        var normalizedPeerId = peerId.Trim();
        var peer = State.Peers.FirstOrDefault(p => string.Equals(p.PeerId, normalizedPeerId, StringComparison.OrdinalIgnoreCase));
        var now = _clock.GetUtcNow();
        var (deliveredDirect, casHash, note) = await MeshSkillSharingService.TryPushDirectToPeerAsync(
            Id.Brain, peer, rawBundleBytes, normalizedCard.BundleCasHash, State.RevocationEpoch, trustStore, egress, now);
        var storedCard = normalizedCard with { SourcePeerId = string.IsNullOrWhiteSpace(normalizedCard.SourcePeerId) ? Id.Brain.Value : normalizedCard.SourcePeerId, BundleCasHash = casHash, SharedAtUtc = normalizedCard.SharedAtUtc ?? now };
        var nextSeq = await CommitSharedCardAsync(normalizedPeerId, storedCard);
        return new MeshSharedSkillReceipt(normalizedPeerId, storedCard.SkillId, storedCard.Sha256, deliveredDirect, nextSeq, storedCard.SharedAtUtc!.Value, note);
    }

    public async Task<MeshSharedSkillReceipt> ReceiveSharedSkill(MeshSharedSkillCard card)
    {
        RequireOwnerOrModule();
        ArgumentNullException.ThrowIfNull(card);
        var (normalizedCard, rawBundleBytes) = MeshSkillSharingService.ValidateSharedSkillCard(card);
        var now = _clock.GetUtcNow();
        var (resolvedCard, deliveredDirect, note) = rawBundleBytes is { Length: > 0 }
            ? (normalizedCard, false, null)
            : await MeshSkillSharingService.TryFetchOutOfBandAsync(Id.Brain, State.Peers, normalizedCard, State.RevocationEpoch, trustStore, egress, now);

        if (rawBundleBytes is null or { Length: 0 } && !deliveredDirect)
        {
            throw new InvalidOperationException($"Cannot accept shared skill '{resolvedCard.SkillId}' without a verifiable signed bundle payload (inline or downloaded from :7443 /mesh/v1/skills/{{sha256}}).");
        }

        var sourcePeerId = resolvedCard.SourcePeerId?.Trim() ?? string.Empty;
        var storedCard = resolvedCard with { SharedAtUtc = resolvedCard.SharedAtUtc ?? now };
        var nextSeq = await CommitSharedCardAsync(sourcePeerId, storedCard);
        LogSharedSkillReceived(_logger, storedCard.SkillId, storedCard.Sha256, sourcePeerId);
        return new MeshSharedSkillReceipt(sourcePeerId, storedCard.SkillId, storedCard.Sha256, deliveredDirect, nextSeq, storedCard.SharedAtUtc!.Value, note ?? "Verified shared skill card stored cleanly.");
    }

    private async Task<long> CommitSharedCardAsync(string peerId, MeshSharedSkillCard storedCard)
    {
        var nextSeq = State.LastReplicatedSequence + 1;
        var nextState = State with { LastReplicatedSequence = nextSeq, SharedSkills = MeshSkillSharingService.UpsertSharedCard(State.SharedSkills, storedCard) };
        await Save(nextState, new MeshSkillShared(peerId, storedCard.SkillId, storedCard.Sha256));
        SyncTrustStore(nextState);
        return nextSeq;
    }

    private void SyncTrustStore(MeshNeuronState state)
    {
        if (trustStore is not null && !Id.Brain.IsSystem && !string.IsNullOrWhiteSpace(Id.Brain.Value)) { trustStore.UpdateMeshStateOnly(Id.Brain, ToSnapshot(state)); }
        if (tunnelSupervisor is not null && !Id.Brain.IsSystem)
        {
            var shouldProbeStun = state.Peers.Any(static p =>
                Uri.TryCreate(p.EndpointUri, UriKind.Absolute, out var u) && !u.IsLoopback);
            _ = tunnelSupervisor.ReconcilePeersAsync(state.Peers, probeStun: shouldProbeStun);
        }
    }

    private void RequireOwnerOrModule()
    {
        var caller = Context.Caller ?? throw new UnauthorizedAccessException("Mesh mutations require an authenticated owner or module caller.");
        if (caller.Actor is Actor.Kernel or Actor.Module { Id: MeshModule.ManifestName }) { return; }
        if (!caller.IsOwnerPresent || caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException("Only the present brain owner may mutate Mesh peer trust or revocation epochs.");
        }
    }

    private static MeshStatusSnapshot ToSnapshot(MeshNeuronState state) => new(state.RevocationEpoch, state.Peers, state.LastReplicatedSequence);

    [LoggerMessage(Level = LogLevel.Information, Message = "Verified and stored shared skill '{SkillId}' ({Sha256}) from peer '{SourcePeerId}'.")]
    private static partial void LogSharedSkillReceived(ILogger logger, string skillId, string sha256, string sourcePeerId);
}
