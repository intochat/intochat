using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Software.Mesh.Runtime.Mesh.Domain;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Domain;

internal sealed class MeshDirectEnvelopeTransport(
    DynamicMeshTrustStore trustStore,
    MeshPeerClient peerClient,
    TimeProvider? clock = null) : IDirectBrainEnvelopeTransport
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

        await _trustStore.EnsureHydratedAsync(envelope.From.Value, ct).ConfigureAwait(false);

        var now = _clock.GetUtcNow();
        using var localSigningKey = _trustStore.ExportLocalSigningKeyCopy();
        var grant = CapabilityGrantVerifier.MintGrant(
            grantId: $"env-{envelope.MessageId}",
            issuerBrainId: envelope.From,
            issuerSigningKey: localSigningKey,
            subjectPeerId: target.PeerId,
            subjectPublicKeySpki: Convert.FromBase64String(target.PeerSigningSpkiBase64),
            allowedScopes: [MeshScopes.EnvelopeRelay],
            maxStorageBytes: 0,
            maxRequestsPerMinute: Math.Max(120, target.MaxRequestsPerMinute),
            issuedAtUtc: now.AddMinutes(-1),
            expiresAtUtc: now.AddMinutes(5),
            revocationEpoch: _trustStore.GetMinimumRevocationEpoch(envelope.From.Value));

        return await _peerClient.DeliverEnvelopeAsync(endpointUri, grant, envelope, ct).ConfigureAwait(false);
    }
}
