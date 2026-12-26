using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;

namespace IntoChat.Sdk.Identity.Relay;

public interface IDirectBrainEnvelopeTransport
{
    bool HasDirectMeshRoute(BrainId remoteBrain);

    Task<BrainEnvelope?> TryDeliverDirectAsync(BrainEnvelope envelope, CancellationToken ct = default);
}
