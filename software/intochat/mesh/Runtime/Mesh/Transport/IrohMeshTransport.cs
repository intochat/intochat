using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Software.Mesh.Runtime.Mesh.Domain;
using IntoChat.Telemetry;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Transport;

internal sealed record IrohEnvelopeFrame(string EncodedGrantHeader, BrainEnvelope Envelope);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(IrohEnvelopeFrame))]
internal sealed partial class IrohEnvelopeJsonContext : JsonSerializerContext;

/// <summary>
/// 4-Tier automatic NAT-traversal mesh transport:
/// <list type="number">
///   <item>Direct LAN / Loopback QUIC (<c>direct-lan</c>)</item>
///   <item>Direct WAN UDP Hole-Punch (<c>direct-wan</c>)</item>
///   <item>Stateless E2EE QUIC Relay (<c>quic-relay</c>)</item>
///   <item>HTTPS Port-443 Relay (<c>https-443-relay</c>, via <see cref="MeshPeerClient"/>)</item>
/// </list>
/// </summary>
internal sealed class IrohMeshTransport(
    DynamicMeshTrustStore trustStore,
    MeshPeerClient peerClient,
    CapabilityGrantVerifier grantVerifier,
    IrohNodeHost? irohNode = null,
    TimeProvider? clock = null) : IDirectBrainEnvelopeTransport
{
    private readonly DynamicMeshTrustStore _trustStore = trustStore ?? throw new ArgumentNullException(nameof(trustStore));
    private readonly MeshPeerClient _peerClient = peerClient ?? throw new ArgumentNullException(nameof(peerClient));
    private readonly CapabilityGrantVerifier _grantVerifier = grantVerifier ?? throw new ArgumentNullException(nameof(grantVerifier));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public bool HasDirectMeshRoute(BrainId remoteBrain)
        => !remoteBrain.IsSystem && _trustStore.TryGetPeerForBrain(remoteBrain, MeshScopes.EnvelopeRelay, out _);

    public async Task<BrainEnvelope?> TryDeliverDirectAsync(BrainEnvelope envelope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (!_trustStore.TryGetPeerForBrain(envelope.To, MeshScopes.EnvelopeRelay, out var target) || target is null)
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

        // Tiers 1-3: Dial via Iroh QUIC when target carries an Iroh NodeId or iroh:// endpoint
        var irohTarget = ResolveIrohTarget(target);
        if (irohNode is not null && !string.IsNullOrWhiteSpace(irohTarget))
        {
            var frame = new IrohEnvelopeFrame(MeshGrantHeaders.EncodeGrantHeader(grant), envelope);
            var wireBytes = JsonSerializer.SerializeToUtf8Bytes(frame, IrohEnvelopeJsonContext.Default.IrohEnvelopeFrame);
            var sendResult = irohNode.SendWireFrame(irohTarget, wireBytes);
            if (sendResult.Succeeded)
            {
                var pathLabel = sendResult.Tier switch
                {
                    1 => "direct-lan",
                    2 => "direct-wan",
                    _ => "quic-relay",
                };
                IntoChatTelemetry.MeshConnectionPath.Add(1, new KeyValuePair<string, object?>("path", pathLabel));
                IntoChatTelemetry.MeshQuicRttMs.Record(sendResult.RttMs);
                return envelope;
            }

            // QUIC/UDP unreachable -> record relay fallback before attempting Tier-4 HTTPS-443
            IntoChatTelemetry.MeshRelayFallbackCount.Add(1, new KeyValuePair<string, object?>("reason", "quic-unreachable"));
        }

        // Tier 4: HTTPS Port-443 Relay fallback (existing MeshPeerClient)
        if (Uri.TryCreate(target.EndpointUri, UriKind.Absolute, out var endpointUri)
            && string.Equals(endpointUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            IntoChatTelemetry.MeshConnectionPath.Add(1, new KeyValuePair<string, object?>("path", "https-443-relay"));
            return await _peerClient.DeliverEnvelopeAsync(endpointUri, grant, envelope, ct).ConfigureAwait(false);
        }

        return null;
    }

    public BrainEnvelope[] DrainAndVerifyInboundEnvelopes(IrohNodeHost receiverNode, string expectedLocalPeerId)
    {
        ArgumentNullException.ThrowIfNull(receiverNode);
        var verified = new List<BrainEnvelope>();
        while (receiverNode.TryDequeueInboundFrame(out var raw))
        {
            var frame = JsonSerializer.Deserialize(raw, IrohEnvelopeJsonContext.Default.IrohEnvelopeFrame);
            if (frame is null || string.IsNullOrWhiteSpace(frame.EncodedGrantHeader))
            {
                continue;
            }

            var grant = MeshGrantHeaders.DecodeGrantHeader(frame.EncodedGrantHeader);
            if (grant is null || !string.Equals(grant.SubjectPeerId, expectedLocalPeerId, StringComparison.Ordinal))
            {
                continue;
            }

            var decision = _grantVerifier.Verify(grant, grant.SubjectPublicKeySpki, MeshScopes.EnvelopeRelay, 0L);
            if (decision.Allowed)
            {
                verified.Add(frame.Envelope);
            }
        }

        return verified.ToArray();
    }

    private static string? ResolveIrohTarget(MeshPeerTarget target)
    {
        if (!string.IsNullOrWhiteSpace(target.IrohNodeId))
        {
            return target.IrohNodeId.Trim();
        }

        if (!string.IsNullOrWhiteSpace(target.EndpointUri)
            && target.EndpointUri.StartsWith("iroh://", StringComparison.OrdinalIgnoreCase))
        {
            return target.EndpointUri.Trim();
        }

        return null;
    }
}
