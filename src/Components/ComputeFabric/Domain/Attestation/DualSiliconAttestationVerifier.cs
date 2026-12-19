using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.ComputeFabric.Domain.Attestation;

public sealed record SiliconAttestationPolicy(
    IReadOnlyList<byte[]> TrustedAmdArkRootsDer,
    IReadOnlyList<byte[]> TrustedIntelTdxRootsDer,
    IReadOnlyList<byte[]> TrustedNvidiaGpuRootsDer,
    IReadOnlySet<string> TrustedNvidiaRimMeasurementsHex,
    IReadOnlySet<string> TrustedDmVerityRootHashesHex,
    byte MinimumSnpTcbVersion = 1);

public sealed class DualSiliconAttestationVerifier(SiliconAttestationPolicy policy, TimeProvider? clock = null)
{
    public const int SevSnpReportBytes = SevSnpReportVerifier.SevSnpReportBytes;
    public const int SevSnpSignedBodyBytes = SevSnpReportVerifier.SevSnpSignedBodyBytes;
    public const int SevSnpSignatureOffset = SevSnpReportVerifier.SevSnpSignatureOffset;
    public const ulong SevSnpPolicyMigrateMaBit = SevSnpReportVerifier.SevSnpPolicyMigrateMaBit;
    public const ulong SevSnpPolicyDebugBit = SevSnpReportVerifier.SevSnpPolicyDebugBit;
    public const int OffsetVersion = SevSnpReportVerifier.OffsetVersion;
    public const int OffsetPolicy = SevSnpReportVerifier.OffsetPolicy;
    public const int OffsetVmpl = SevSnpReportVerifier.OffsetVmpl;
    public const int OffsetSigAlgo = SevSnpReportVerifier.OffsetSigAlgo;
    public const int OffsetReportData = SevSnpReportVerifier.OffsetReportData;
    public const int OffsetMeasurement = SevSnpReportVerifier.OffsetMeasurement;
    public const int OffsetReportedTcb = SevSnpReportVerifier.OffsetReportedTcb;

    private readonly SiliconAttestationPolicy _policy = policy ?? throw new ArgumentNullException(nameof(policy));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public AttestationVerificationResult Verify(
        ConfidentialEnclaveQuoteBundle bundle,
        ReadOnlySpan<byte> expectedChallengeNonce32,
        ReadOnlySpan<byte> observedTlsPeerSpki,
        IReadOnlySet<string> trustedLaunchMeasurementsHex)
    {
        var now = _clock.GetUtcNow();
        if (ValidatePreconditions(bundle, expectedChallengeNonce32, observedTlsPeerSpki, now) is { } preFailure)
        {
            return preFailure;
        }

        var gpuCheck = NvidiaSpdmAndX509Verifier.VerifyNvidiaGpuSpdmQuote(bundle, expectedChallengeNonce32, _policy, now);
        if (!gpuCheck.Valid)
        {
            return Fail(bundle.CpuTeeKind, bundle.GpuTeeKind, gpuCheck.Error!, now);
        }

        var expectedReportData64 = LinuxTeeQuoteCollector.ComputeReportData64(observedTlsPeerSpki, bundle.GpuSpdmMeasurementQuote, expectedChallengeNonce32);
        return VerifyCpuTee(bundle, expectedReportData64, trustedLaunchMeasurementsHex, now);
    }

    private AttestationVerificationResult? ValidatePreconditions(
        ConfidentialEnclaveQuoteBundle? bundle, ReadOnlySpan<byte> expectedChallengeNonce32, ReadOnlySpan<byte> observedTlsPeerSpki, DateTimeOffset now)
    {
        if (bundle is null) { return Fail("unknown", "unknown", "ConfidentialEnclaveQuoteBundle is null.", now); }
        if (expectedChallengeNonce32.Length != 32) { return Fail(bundle.CpuTeeKind, bundle.GpuTeeKind, "Expected 32-byte challenge nonce.", now); }
        if (observedTlsPeerSpki.IsEmpty || bundle.BoundServerMtlsSpki is not { Length: > 0 }
            || !CryptographicOperations.FixedTimeEquals(observedTlsPeerSpki, bundle.BoundServerMtlsSpki))
        {
            return Fail(bundle.CpuTeeKind, bundle.GpuTeeKind, "Observed TLS 1.3 peer SPKI does not match quote bundle's BoundServerMtlsSpki (MITM relay detected!).", now);
        }

        return _policy.TrustedDmVerityRootHashesHex.Count > 0 && !_policy.TrustedDmVerityRootHashesHex.Contains(bundle.ExpectedDmVerityRootHash ?? string.Empty)
            ? Fail(bundle.CpuTeeKind, bundle.GpuTeeKind, $"Enclave dm-verity root hash '{bundle.ExpectedDmVerityRootHash}' is not in the pinned release allowlist.", now)
            : null;
    }

    private AttestationVerificationResult VerifyCpuTee(
        ConfidentialEnclaveQuoteBundle bundle, ReadOnlySpan<byte> expectedReportData64, IReadOnlySet<string> trustedLaunchMeasurementsHex, DateTimeOffset now)
    {
        if (string.Equals(bundle.CpuTeeKind, ConfidentialTeeKinds.AmdSevSnp, StringComparison.Ordinal))
        {
            var snp = SevSnpReportVerifier.Verify(bundle.CpuAttestationReport, bundle.CpuCertChainDer, expectedReportData64, trustedLaunchMeasurementsHex, _policy, now);
            return new AttestationVerificationResult(snp.Valid, bundle.CpuTeeKind, bundle.GpuTeeKind, snp.MeasurementHex, bundle.ExpectedDmVerityRootHash, snp.Error, now);
        }

        if (string.Equals(bundle.CpuTeeKind, ConfidentialTeeKinds.IntelTdx, StringComparison.Ordinal))
        {
            var tdx = IntelTdxQuoteVerifier.VerifyTdxQuote(bundle.CpuAttestationReport, bundle.CpuCertChainDer, expectedReportData64, trustedLaunchMeasurementsHex, _policy.TrustedIntelTdxRootsDer, now);
            return new AttestationVerificationResult(tdx.IsValid, bundle.CpuTeeKind, bundle.GpuTeeKind, tdx.LaunchMeasurementHex, bundle.ExpectedDmVerityRootHash, tdx.FailureReason, now);
        }

        return Fail(bundle.CpuTeeKind, bundle.GpuTeeKind, $"Unsupported CPU TEE kind '{bundle.CpuTeeKind}'.", now);
    }

    internal static (bool Valid, X509Certificate2? LeafCert, string? Error) VerifyPinnedX509Chain(
        byte[][]? certChainDer,
        IReadOnlyList<byte[]> pinnedRootsDer,
        DateTimeOffset validationUtc,
        string label)
        => NvidiaSpdmAndX509Verifier.VerifyPinnedX509Chain(certChainDer, pinnedRootsDer, validationUtc, label);

    public static byte[] BuildSignedSevSnpReport(
        ECDsa vcekPrivateKeyP384,
        ulong guestPolicy,
        uint vmpl,
        byte snpTcbSpl,
        ReadOnlySpan<byte> launchMeasurement48,
        ReadOnlySpan<byte> reportData64,
        uint version = 2)
        => SevSnpReportVerifier.BuildSignedSevSnpReport(
            vcekPrivateKeyP384, guestPolicy, vmpl, snpTcbSpl, launchMeasurement48, reportData64, version);

    private static AttestationVerificationResult Fail(string cpuKind, string gpuKind, string reason, DateTimeOffset now)
        => new(false, cpuKind, gpuKind, null, null, reason, now);
}
