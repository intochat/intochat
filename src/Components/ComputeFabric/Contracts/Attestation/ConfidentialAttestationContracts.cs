namespace IntoChat.ComputeFabric;

/// <summary>
/// Pinned silicon attestation policy and verified enclave receipt contracts for Tier-2 Confidential Cloud TEEs (#974, #981).
/// </summary>
public static class ConfidentialTeeKinds
{
    public const string AmdSevSnp = "amd-sev-snp";
    public const string IntelTdx = "intel-tdx";
    public const string NvidiaCcH200 = "nvidia-cc-h200";
    public const string NvidiaCcB200 = "nvidia-cc-b200";
    public const string ReportDataDomainPrefix = "intochat-tee-v1";
}

public sealed record AttestationVerificationResult(
    bool IsValid,
    string CpuTeeKind,
    string GpuTeeKind,
    string? LaunchMeasurementHex,
    string? DmVerityRootHash,
    string? FailureReason,
    DateTimeOffset VerifiedAtUtc);

public sealed record VerifiedEnclaveAttestationReceipt(
    string CpuTeeKind,
    string GpuTeeKind,
    string LaunchMeasurementHex,
    string DmVerityRootHash,
    string BoundSpkiSha256Hex,
    DateTimeOffset VerifiedAtUtc,
    string RawQuoteSummaryJson);
