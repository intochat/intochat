using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Invocation;
using DigitalBrain.Runtime.Http.Mesh;

namespace IntoChat.Mesh.Domain;

/// <summary>
/// Direct serverless P2P <c>:7443 /mesh/v1/envelopes</c> cross-brain envelope router:
/// delivers E2EE <see cref="BrainEnvelope"/> messages directly over WireGuard + TLS 1.3 mTLS whenever a Friend brain
/// has an active <see cref="MeshPeerTarget"/> with <see cref="MeshScopes.EnvelopeRelay"/>, eliminating central Cloud server latency
/// and falling back cleanly to store-and-forward relay only when the peer is offline.
/// </summary>
public sealed class MeshDirectEnvelopeTransport(
    DynamicMeshTrustStore trustStore,
    MeshPeerClient peerClient,
    TimeProvider? clock = null)
{
    private readonly DynamicMeshTrustStore _trustStore = trustStore ?? throw new ArgumentNullException(nameof(trustStore));
    private readonly MeshPeerClient _peerClient = peerClient ?? throw new ArgumentNullException(nameof(peerClient));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public bool HasDirectMeshRoute(BrainId remoteBrain)
        => !remoteBrain.IsSystem && _trustStore.TryGetPeerForBrain(remoteBrain, MeshScopes.EnvelopeRelay, out _);

    public async Task<BrainEnvelope?> TryDeliverDirectAsync(BrainEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (!_trustStore.TryGetPeerForBrain(envelope.To, MeshScopes.EnvelopeRelay, out var target)
            || target is null
            || !Uri.TryCreate(target.EndpointUri, UriKind.Absolute, out var endpointUri))
        {
            return null;
        }

        var now = _clock.GetUtcNow();
        using var localSigningKey = _trustStore.ExportLocalSigningKeyCopy();
        var subjectSpki = Convert.FromBase64String(target.PeerSigningSpkiBase64);

        var grant = CapabilityGrantVerifier.MintGrant(
            grantId: $"env-{envelope.MessageId}",
            issuerBrainId: envelope.From,
            issuerSigningKey: localSigningKey,
            subjectPeerId: target.PeerId,
            subjectPublicKeySpki: subjectSpki,
            allowedScopes: [MeshScopes.EnvelopeRelay],
            maxStorageBytes: 0,
            maxRequestsPerMinute: Math.Max(120, target.MaxRequestsPerMinute),
            issuedAtUtc: now.AddMinutes(-1),
            expiresAtUtc: now.AddMinutes(5),
            revocationEpoch: _trustStore.GetMinimumRevocationEpoch(envelope.From.Value));

        return await _peerClient.DeliverEnvelopeAsync(endpointUri, grant, envelope, ct).ConfigureAwait(false);
    }
}
