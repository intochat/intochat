namespace DigitalBrain.Capabilities.Mesh;

public sealed record MeshQuoteVerificationResult(
    bool IsValid,
    string? FailureReason = null,
    string? VerifiedMeasurement = null);

public interface IMeshQuoteVerifier
{
    ValueTask<MeshQuoteVerificationResult> VerifyQuoteAsync(
        ConfidentialAttestationChallenge challenge,
        ConfidentialEnclaveQuoteBundle quoteBundle,
        CancellationToken ct = default);
}
