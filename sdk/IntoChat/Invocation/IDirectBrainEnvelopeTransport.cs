namespace IntoChat.Invocation;

public interface IDirectBrainEnvelopeTransport
{
    bool HasDirectMeshRoute(BrainId remoteBrain);

    Task<BrainEnvelope?> TryDeliverDirectAsync(BrainEnvelope envelope, CancellationToken ct = default);
}
