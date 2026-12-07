using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Runtime.Http.Mesh;

namespace IntoChat.Mesh.Domain;

/// <summary>
/// Routes opt-in sandboxed compute requests (<c>mesh.compute.embed</c>, <c>mesh.compute.llm</c>) to a trusted Mesh peer
/// (e.g. a Friend's GPU desktop over Headscale/Tailscale or a managed Cloud compute endpoint).
/// </summary>
public sealed class MeshComputeRouter
{
    private readonly MeshPeerClient _client;

    public MeshComputeRouter(MeshPeerClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
    }

    public async Task<MeshComputeResponse> ExecuteOnPeerAsync(
        Uri peerEndpointUri,
        PeerCapabilityGrant grant,
        MeshComputeRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(peerEndpointUri);
        ArgumentNullException.ThrowIfNull(grant);
        ArgumentNullException.ThrowIfNull(request);

        if (request.Scope is not (MeshScopes.ComputeEmbed or MeshScopes.ComputeLlm))
        {
            throw new ArgumentException($"Unsupported Mesh compute scope '{request.Scope}'.", nameof(request));
        }

        if (!grant.AllowedScopes.Contains(request.Scope, StringComparer.Ordinal))
        {
            throw new UnauthorizedAccessException($"PeerCapabilityGrant '{grant.GrantId}' does not authorize scope '{request.Scope}'.");
        }

        return await _client.ExecuteComputeAsync(peerEndpointUri, grant, request, ct).ConfigureAwait(false);
    }
}
