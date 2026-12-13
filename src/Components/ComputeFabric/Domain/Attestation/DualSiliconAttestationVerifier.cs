using System.Buffers.Binary;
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

/// <summary>
/// Client-side dual-silicon remote attestation verifier (#976, #977):
/// <list type="bullet">
/// <item>Validates AMD SEV-SNP 1184-byte <c>ATTESTATION_REPORT</c> (<c>version &gt;= 2</c>, <c>POLICY.DEBUG == 0</c> bit 19, <c>POLICY.MIGRATE_MA == 0</c> bit 18, <c>VMPL == 0</c>, <c>REPORTED_TCB</c> SPL floor, pinned 48-byte <c>MEASUREMENT</c>, and <c>ARK -&gt; ASK -&gt; VCEK</c> ECDSA-P384 signature) OR Intel TDX v4/v5 quote via <see cref="IntelTdxQuoteVerifier"/>.</item>
/// <item>Validates NVIDIA Hopper H200 / Blackwell B200 Confidential Computing SPDM quote (<c>CC_ON</c>, <c>DEVTOOLS_OFF</c>, <c>PCIE_IDE</c>, fresh 32-byte nonce, pinned RIM measurement, and <c>NVIDIA Device Root -&gt; GPU Attestation</c> ECDSA-P384 chain).</item>
/// <item>Cryptographically binds the active TLS 1.3 peer certificate's <c>observedTlsPeerSpki</c> inside the hardware-signed <c>report_data[64]</c> so a malicious cloud hypervisor cannot relay an authentic silicon quote onto an unencrypted MITM VM!</item>
/// </list>
/// </summary>
public sealed class DualSiliconAttestationVerifier
{
    public const int SevSnpReportBytes = 1184;
    public const int SevSnpSignedBodyBytes = 0x2A0; // 672 bytes signed by VCEK ECDSA-P384
    public const int SevSnpSignatureOffset = 0x2A0; // r[72] at 0x2A0, s[72] at 0x2E8 (little-endian P-384 scalars)
    public const ulong SevSnpPolicyMigrateMaBit = 1UL << 18;
    public const ulong SevSnpPolicyDebugBit = 1UL << 19;

    // Key AMD SEV-SNP v2 ATTESTATION_REPORT field offsets:
    // 0x000: uint32 version (>= 2)
    // 0x004: uint32 guest_svn
    // 0x008: uint64 policy
    // 0x028: uint32 vmpl (must be 0)
    // 0x030: uint32 signature_algo (1 = ECDSA P-384 with SHA-384)
    // 0x038: uint64 current_tcb (byte 0 = blSPL, byte 1 = teeSPL, byte 6 = snpSPL, byte 7 = ucodeSPL)
    // 0x050: byte[64] report_data
    // 0x090: byte[48] measurement (LAUNCH_DIGEST)
    // 0x180: uint64 reported_tcb
    public const int OffsetVersion = 0x000;
    public const int OffsetPolicy = 0x008;
    public const int OffsetVmpl = 0x028;
    public const int OffsetSigAlgo = 0x030;
    public const int OffsetReportData = 0x050;
    public const int OffsetMeasurement = 0x090;
    public const int OffsetReportedTcb = 0x180;

    private readonly SiliconAttestationPolicy _policy;
    private readonly TimeProvider _clock;

    public DualSiliconAttestationVerifier(SiliconAttestationPolicy policy, TimeProvider? clock = null)
    {
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _clock = clock ?? TimeProvider.System;
    }

    public AttestationVerificationResult Verify(
        ConfidentialEnclaveQuoteBundle bundle,
        ReadOnlySpan<byte> expectedChallengeNonce32,
        ReadOnlySpan<byte> observedTlsPeerSpki,
        IReadOnlySet<string> trustedLaunchMeasurementsHex)
    {
        var now = _clock.GetUtcNow();
        if (bundle is null)
        {
            return Fail("unknown", "unknown", "ConfidentialEnclaveQuoteBundle is null.", now);
        }

        if (expectedChallengeNonce32.Length != 32)
        {
            return Fail(bundle.CpuTeeKind, bundle.GpuTeeKind, "Expected 32-byte challenge nonce.", now);
        }

        if (observedTlsPeerSpki.IsEmpty || bundle.BoundServerMtlsSpki is not { Length: > 0 }
            || !CryptographicOperations.FixedTimeEquals(observedTlsPeerSpki, bundle.BoundServerMtlsSpki))
        {
            return Fail(
                bundle.CpuTeeKind,
                bundle.GpuTeeKind,
                "Observed TLS 1.3 peer SPKI does not match quote bundle's BoundServerMtlsSpki (MITM relay detected!).",
                now);
        }

        if (_policy.TrustedDmVerityRootHashesHex.Count > 0
            && !_policy.TrustedDmVerityRootHashesHex.Contains(bundle.ExpectedDmVerityRootHash ?? string.Empty))
        {
            return Fail(
                bundle.CpuTeeKind,
                bundle.GpuTeeKind,
                $"Enclave dm-verity root hash '{bundle.ExpectedDmVerityRootHash}' is not in the pinned release allowlist.",
                now);
        }

        // 1. Verify NVIDIA Hopper/Blackwell Confidential Computing GPU SPDM Quote + RIM + Cert Chain
        var gpuCheck = VerifyNvidiaGpuSpdmQuote(bundle, expectedChallengeNonce32, now);
        if (!gpuCheck.Valid)
        {
            return Fail(bundle.CpuTeeKind, bundle.GpuTeeKind, gpuCheck.Error!, now);
        }

        // 2. Compute expected 64-byte hardware report_data binding:
        // SHA-512("intochat-tee-v1" || observedTlsPeerSpki || SHA-256(gpuSpdmQuote) || expectedChallengeNonce32)
        var expectedReportData64 = LinuxTeeQuoteCollector.ComputeReportData64(
            observedTlsPeerSpki,
            bundle.GpuSpdmMeasurementQuote,
            expectedChallengeNonce32);

        // 3. Dispatch CPU TEE verification (AMD SEV-SNP or Intel TDX)
        if (string.Equals(bundle.CpuTeeKind, ConfidentialTeeKinds.AmdSevSnp, StringComparison.Ordinal))
        {
            var snp = VerifyAmdSevSnpReport(
                bundle.CpuAttestationReport,
                bundle.CpuCertChainDer,
                expectedReportData64,
                trustedLaunchMeasurementsHex,
                now);
            if (!snp.Valid)
            {
                return new AttestationVerificationResult(
                    IsValid: false,
                    bundle.CpuTeeKind,
                    bundle.GpuTeeKind,
                    snp.MeasurementHex,
                    bundle.ExpectedDmVerityRootHash,
                    snp.Error,
                    now);
            }

            return new AttestationVerificationResult(
                IsValid: true,
                bundle.CpuTeeKind,
                bundle.GpuTeeKind,
                snp.MeasurementHex,
                bundle.ExpectedDmVerityRootHash,
                FailureReason: null,
                VerifiedAtUtc: now);
        }

        if (string.Equals(bundle.CpuTeeKind, ConfidentialTeeKinds.IntelTdx, StringComparison.Ordinal))
        {
            var tdx = IntelTdxQuoteVerifier.VerifyTdxQuote(
                bundle.CpuAttestationReport,
                bundle.CpuCertChainDer,
                expectedReportData64,
                trustedLaunchMeasurementsHex,
                _policy.TrustedIntelTdxRootsDer,
                now);
            return new AttestationVerificationResult(
                IsValid: tdx.IsValid,
                bundle.CpuTeeKind,
                bundle.GpuTeeKind,
                tdx.LaunchMeasurementHex,
                bundle.ExpectedDmVerityRootHash,
                tdx.FailureReason,
                now);
        }

        return Fail(bundle.CpuTeeKind, bundle.GpuTeeKind, $"Unsupported CPU TEE kind '{bundle.CpuTeeKind}'.", now);
    }

    private (bool Valid, string? MeasurementHex, string? Error) VerifyAmdSevSnpReport(
        byte[]? reportBytes,
        byte[][]? certChainDer,
        ReadOnlySpan<byte> expectedReportData64,
        IReadOnlySet<string> trustedLaunchMeasurementsHex,
        DateTimeOffset now)
    {
        if (reportBytes is null || reportBytes.Length < SevSnpReportBytes)
        {
            return (false, null, $"AMD SEV-SNP attestation report must be {SevSnpReportBytes} bytes.");
        }

        var span = reportBytes.AsSpan();
        var version = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(OffsetVersion, 4));
        if (version < 2)
        {
            return (false, null, $"AMD SEV-SNP report version {version} is below required v2.");
        }

        var guestPolicy = BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(OffsetPolicy, 8));
        if ((guestPolicy & SevSnpPolicyDebugBit) != 0)
        {
            return (false, null, "AMD SEV-SNP report rejected: GUEST_POLICY.DEBUG (bit 19) is 1!");
        }

        if ((guestPolicy & SevSnpPolicyMigrateMaBit) != 0)
        {
            return (false, null, "AMD SEV-SNP report rejected: GUEST_POLICY.MIGRATE_MA (bit 18) is 1!");
        }

        var vmpl = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(OffsetVmpl, 4));
        if (vmpl != 0)
        {
            return (false, null, $"AMD SEV-SNP report rejected: VMPL must be 0, got {vmpl}.");
        }

        var sigAlgo = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(OffsetSigAlgo, 4));
        if (sigAlgo != 1)
        {
            return (false, null, $"Unsupported AMD SEV-SNP signature algorithm {sigAlgo} (expected 1 = ECDSA-P384-SHA384).");
        }

        var snpSpl = span[OffsetReportedTcb + 6];
        if (snpSpl < _policy.MinimumSnpTcbVersion)
        {
            return (false, null, $"AMD SEV-SNP TCB downgrade rejected: snpSPL={snpSpl} < minimum {_policy.MinimumSnpTcbVersion}.");
        }

        var measurementHex = Convert.ToHexStringLower(span.Slice(OffsetMeasurement, 48));
        if (!trustedLaunchMeasurementsHex.Contains(measurementHex))
        {
            return (false, measurementHex, $"AMD SEV-SNP LAUNCH_DIGEST '{measurementHex}' is not in the trusted UKI measurement set.");
        }

        var reportData = span.Slice(OffsetReportData, 64);
        if (!CryptographicOperations.FixedTimeEquals(reportData, expectedReportData64))
        {
            return (false, measurementHex, "AMD SEV-SNP REPORT_DATA does not match TLS peer SPKI + GPU SPDM + challenge nonce binding.");
        }

        var chain = VerifyPinnedX509Chain(certChainDer, _policy.TrustedAmdArkRootsDer, now, "AMD ARK/ASK/VCEK");
        if (!chain.Valid || chain.LeafCert is null)
        {
            return (false, measurementHex, chain.Error);
        }

        using var vcekCert = chain.LeafCert;
        using var vcekEcdsa = vcekCert.GetECDsaPublicKey();
        if (vcekEcdsa is null)
        {
            return (false, measurementHex, "AMD VCEK certificate does not carry an ECDSA P-384 public key.");
        }

        // AMD SEV-SNP stores r (48B) in little-endian at 0x2A0..0x2D0 (padded to 72B) and s (48B) in little-endian at 0x2E8..0x318
        Span<byte> ieeeP384Sig = stackalloc byte[96];
        for (var i = 0; i < 48; i++)
        {
            ieeeP384Sig[i] = span[SevSnpSignatureOffset + (47 - i)];
            ieeeP384Sig[48 + i] = span[SevSnpSignatureOffset + 72 + (47 - i)];
        }

        if (!vcekEcdsa.VerifyData(
                span[..SevSnpSignedBodyBytes],
                ieeeP384Sig,
                HashAlgorithmName.SHA384,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
        {
            return (false, measurementHex, "AMD VCEK ECDSA-P384 signature verification failed on SEV-SNP report.");
        }

        return (true, measurementHex, null);
    }

    private (bool Valid, string? Error) VerifyNvidiaGpuSpdmQuote(
        ConfidentialEnclaveQuoteBundle bundle,
        ReadOnlySpan<byte> expectedNonce32,
        DateTimeOffset now)
    {
        if (bundle.GpuTeeKind is not (ConfidentialTeeKinds.NvidiaCcH200 or ConfidentialTeeKinds.NvidiaCcB200))
        {
            return (false, $"Unsupported NVIDIA Confidential Computing GPU SKU '{bundle.GpuTeeKind}'.");
        }

        var quote = bundle.GpuSpdmMeasurementQuote;
        if (quote is null || quote.Length < 72 || !quote.AsSpan(0, 4).SequenceEqual("NVCC"u8) || quote[4] != 1)
        {
            return (false, "Malformed NVIDIA Confidential Computing SPDM measurement quote.");
        }

        var flags = quote[5];
        if ((flags & 0x01) == 0)
        {
            return (false, "NVIDIA GPU SPDM quote rejected: Confidential Compute mode is OFF.");
        }

        if ((flags & 0x02) == 0)
        {
            return (false, "NVIDIA GPU SPDM quote rejected: GPU DevTools mode is ON!");
        }

        if ((flags & 0x04) == 0)
        {
            return (false, "NVIDIA GPU SPDM quote rejected: PCIe IDE encryption is inactive.");
        }

        var quoteNonce = quote.AsSpan(6, 32);
        if (!CryptographicOperations.FixedTimeEquals(quoteNonce, expectedNonce32))
        {
            return (false, "NVIDIA GPU SPDM quote challenge nonce mismatch (stale or replayed GPU quote).");
        }

        var rimHex = Convert.ToHexStringLower(quote.AsSpan(38, 32));
        if (_policy.TrustedNvidiaRimMeasurementsHex.Count > 0 && !_policy.TrustedNvidiaRimMeasurementsHex.Contains(rimHex))
        {
            return (false, $"NVIDIA GPU RIM firmware measurement '{rimHex}' is not in the pinned Hopper/Blackwell RIM manifest.");
        }

        var sigLen = BinaryPrimitives.ReadUInt16LittleEndian(quote.AsSpan(70, 2));
        if (quote.Length < 72 + sigLen)
        {
            return (false, "Truncated NVIDIA GPU SPDM ECDSA-P384 signature.");
        }

        var chain = VerifyPinnedX509Chain(bundle.GpuCertChainDer, _policy.TrustedNvidiaGpuRootsDer, now, "NVIDIA GPU Attestation");
        if (!chain.Valid || chain.LeafCert is null)
        {
            return (false, chain.Error);
        }

        using var leaf = chain.LeafCert;
        using var ecdsa = leaf.GetECDsaPublicKey();
        if (ecdsa is null)
        {
            return (false, "NVIDIA GPU attestation certificate does not contain an ECDSA public key.");
        }

        if (!ecdsa.VerifyData(
                quote.AsSpan(0, 70),
                quote.AsSpan(72, sigLen),
                HashAlgorithmName.SHA384,
                DSASignatureFormat.Rfc3279DerSequence))
        {
            return (false, "NVIDIA GPU SPDM ECDSA-P384 signature verification failed.");
        }

        return (true, null);
    }

    internal static (bool Valid, X509Certificate2? LeafCert, string? Error) VerifyPinnedX509Chain(
        byte[][]? certChainDer,
        IReadOnlyList<byte[]> pinnedRootsDer,
        DateTimeOffset validationUtc,
        string label)
    {
        if (certChainDer is null || certChainDer.Length == 0)
        {
            return (false, null, $"{label} certificate chain is empty.");
        }

        if (pinnedRootsDer is null || pinnedRootsDer.Count == 0)
        {
            return (false, null, $"{label} pinned silicon root CA list is empty.");
        }

        X509Certificate2? leaf = null;
        using var chain = new X509Chain();
        try
        {
            leaf = X509CertificateLoader.LoadCertificate(certChainDer[0]);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.VerificationTimeIgnored = false;
            chain.ChainPolicy.VerificationTime = validationUtc.UtcDateTime;

            for (var i = 1; i < certChainDer.Length; i++)
            {
                chain.ChainPolicy.ExtraStore.Add(X509CertificateLoader.LoadCertificate(certChainDer[i]));
            }

            foreach (var rootBytes in pinnedRootsDer)
            {
                chain.ChainPolicy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificate(rootBytes));
            }

            if (!chain.Build(leaf))
            {
                var statusMsg = string.Join("; ", chain.ChainStatus.Select(static s => $"{s.Status}: {s.StatusInformation?.Trim()}"));
                leaf.Dispose();
                return (false, null, $"{label} X.509 silicon chain validation failed: {statusMsg}");
            }

            return (true, leaf, null);
        }
        catch (CryptographicException ex)
        {
            leaf?.Dispose();
            return (false, null, $"{label} certificate parsing failed: {ex.Message}");
        }
        finally
        {
            foreach (var extra in chain.ChainPolicy.ExtraStore) { extra.Dispose(); }
            foreach (var root in chain.ChainPolicy.CustomTrustStore) { root.Dispose(); }
        }
    }

    /// <summary>
    /// Builds a spec-accurate 1184-byte AMD SEV-SNP v2 <c>ATTESTATION_REPORT</c> signed by an ECDSA P-384 VCEK private key.
    /// </summary>
    public static byte[] BuildSignedSevSnpReport(
        ECDsa vcekPrivateKeyP384,
        ulong guestPolicy,
        uint vmpl,
        byte snpTcbSpl,
        ReadOnlySpan<byte> launchMeasurement48,
        ReadOnlySpan<byte> reportData64,
        uint version = 2)
    {
        ArgumentNullException.ThrowIfNull(vcekPrivateKeyP384);
        if (launchMeasurement48.Length != 48 || reportData64.Length != 64)
        {
            throw new ArgumentException("SEV-SNP report requires 48-byte launch measurement and 64-byte report_data.");
        }

        var report = new byte[SevSnpReportBytes];
        BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(OffsetVersion, 4), version);
        BinaryPrimitives.WriteUInt64LittleEndian(report.AsSpan(OffsetPolicy, 8), guestPolicy);
        BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(OffsetVmpl, 4), vmpl);
        BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(OffsetSigAlgo, 4), 1U); // ECDSA-P384-SHA384
        report[OffsetReportedTcb + 6] = snpTcbSpl;
        reportData64.CopyTo(report.AsSpan(OffsetReportData, 64));
        launchMeasurement48.CopyTo(report.AsSpan(OffsetMeasurement, 48));

        var ieeeSig = vcekPrivateKeyP384.SignData(
            report.AsSpan(0, SevSnpSignedBodyBytes),
            HashAlgorithmName.SHA384,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        // Encode r (48B) and s (48B) in little-endian inside 72-byte AMD SEV-SNP slots
        for (var i = 0; i < 48; i++)
        {
            report[SevSnpSignatureOffset + i] = ieeeSig[47 - i];
            report[SevSnpSignatureOffset + 72 + i] = ieeeSig[48 + (47 - i)];
        }

        return report;
    }

    private static AttestationVerificationResult Fail(string cpuKind, string gpuKind, string reason, DateTimeOffset now)
        => new(false, cpuKind, gpuKind, null, null, reason, now);
}
