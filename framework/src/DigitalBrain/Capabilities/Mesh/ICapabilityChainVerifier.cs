namespace DigitalBrain.Capabilities.Mesh;

public sealed record CapabilityChainVerificationResult(
    bool IsValid,
    string? FailureReason = null,
    int ChainDepth = 0);

public interface ICapabilityChainVerifier
{
    ValueTask<CapabilityChainVerificationResult> VerifyChainAsync(
        IReadOnlyList<DelegatedCapabilityToken> chain,
        string requiredScope,
        BrainId verifierBrainId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
