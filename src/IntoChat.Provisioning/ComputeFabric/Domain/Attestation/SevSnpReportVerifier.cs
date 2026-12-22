using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace IntoChat.ComputeFabric.Domain.Attestation;

internal static class SevSnpReportVerifier
{
    public const int SevSnpReportBytes = 1184;
    public const int SevSnpSignedBodyBytes = 0x2A0;
    public const int SevSnpSignatureOffset = 0x2A0;
    public const ulong SevSnpPolicyMigrateMaBit = 1UL << 18;
    public const ulong SevSnpPolicyDebugBit = 1UL << 19;
    public const int OffsetVersion = 0x000;
    public const int OffsetPolicy = 0x008;
    public const int OffsetVmpl = 0x028;
    public const int OffsetSigAlgo = 0x030;
    public const int OffsetReportData = 0x050;
    public const int OffsetMeasurement = 0x090;
    public const int OffsetReportedTcb = 0x180;

    public static (bool Valid, string? MeasurementHex, string? Error) Verify(
        byte[]? reportBytes, byte[][]? certChainDer, ReadOnlySpan<byte> expectedReportData64,
        IReadOnlySet<string> trustedLaunchMeasurementsHex, SiliconAttestationPolicy policy, DateTimeOffset now)
    {
        if (reportBytes is null || reportBytes.Length < SevSnpReportBytes) { return (false, null, $"AMD SEV-SNP attestation report must be {SevSnpReportBytes} bytes."); }
        var span = reportBytes.AsSpan();
        if (ValidateHeaderAndPolicy(span, policy.MinimumSnpTcbVersion) is { } headerError) { return (false, null, headerError); }
        var measurementHex = Convert.ToHexStringLower(span.Slice(OffsetMeasurement, 48));
        if (!trustedLaunchMeasurementsHex.Contains(measurementHex)) { return (false, measurementHex, $"AMD SEV-SNP LAUNCH_DIGEST '{measurementHex}' is not in the trusted UKI measurement set."); }
        if (!CryptographicOperations.FixedTimeEquals(span.Slice(OffsetReportData, 64), expectedReportData64)) { return (false, measurementHex, "AMD SEV-SNP REPORT_DATA does not match TLS peer SPKI + GPU SPDM + challenge nonce binding."); }
        return VerifySignature(span, measurementHex, certChainDer, policy.TrustedAmdArkRootsDer, now);
    }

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
        BinaryPrimitives.WriteUInt32LittleEndian(report.AsSpan(OffsetSigAlgo, 4), 1U);
        report[OffsetReportedTcb + 6] = snpTcbSpl;
        reportData64.CopyTo(report.AsSpan(OffsetReportData, 64));
        launchMeasurement48.CopyTo(report.AsSpan(OffsetMeasurement, 48));
        WriteLittleEndianSignature(report, vcekPrivateKeyP384.SignData(report.AsSpan(0, SevSnpSignedBodyBytes), HashAlgorithmName.SHA384, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        return report;
    }

    private static void WriteLittleEndianSignature(byte[] report, byte[] ieeeSig)
    {
        for (var i = 0; i < 48; i++)
        {
            report[SevSnpSignatureOffset + i] = ieeeSig[47 - i];
            report[SevSnpSignatureOffset + 72 + i] = ieeeSig[48 + (47 - i)];
        }
    }

    private static string? ValidateHeaderAndPolicy(ReadOnlySpan<byte> span, byte minimumSnpTcbVersion)
    {
        var version = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(OffsetVersion, 4));
        if (version < 2) { return $"AMD SEV-SNP report version {version} is below required v2."; }
        var guestPolicy = BinaryPrimitives.ReadUInt64LittleEndian(span.Slice(OffsetPolicy, 8));
        if ((guestPolicy & SevSnpPolicyDebugBit) != 0) { return "AMD SEV-SNP report rejected: GUEST_POLICY.DEBUG (bit 19) is 1!"; }
        if ((guestPolicy & SevSnpPolicyMigrateMaBit) != 0) { return "AMD SEV-SNP report rejected: GUEST_POLICY.MIGRATE_MA (bit 18) is 1!"; }
        var vmpl = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(OffsetVmpl, 4));
        if (vmpl != 0) { return $"AMD SEV-SNP report rejected: VMPL must be 0, got {vmpl}."; }
        var sigAlgo = BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(OffsetSigAlgo, 4));
        if (sigAlgo != 1) { return $"Unsupported AMD SEV-SNP signature algorithm {sigAlgo} (expected 1 = ECDSA-P384-SHA384)."; }
        var snpSpl = span[OffsetReportedTcb + 6];
        return snpSpl < minimumSnpTcbVersion ? $"AMD SEV-SNP TCB downgrade rejected: snpSPL={snpSpl} < minimum {minimumSnpTcbVersion}." : null;
    }

    private static (bool Valid, string? MeasurementHex, string? Error) VerifySignature(
        ReadOnlySpan<byte> span, string measurementHex, byte[][]? certChainDer, IReadOnlyList<byte[]> trustedRoots, DateTimeOffset now)
    {
        var chain = NvidiaSpdmAndX509Verifier.VerifyPinnedX509Chain(certChainDer, trustedRoots, now, "AMD ARK/ASK/VCEK");
        if (!chain.Valid || chain.LeafCert is null) { return (false, measurementHex, chain.Error); }
        using var vcekCert = chain.LeafCert;
        using var vcekEcdsa = vcekCert.GetECDsaPublicKey();
        if (vcekEcdsa is null) { return (false, measurementHex, "AMD VCEK certificate does not carry an ECDSA P-384 public key."); }

        Span<byte> ieeeP384Sig = stackalloc byte[96];
        for (var i = 0; i < 48; i++)
        {
            ieeeP384Sig[i] = span[SevSnpSignatureOffset + (47 - i)];
            ieeeP384Sig[48 + i] = span[SevSnpSignatureOffset + 72 + (47 - i)];
        }

        var ok = vcekEcdsa.VerifyData(span[..SevSnpSignedBodyBytes], ieeeP384Sig, HashAlgorithmName.SHA384, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return ok ? (true, measurementHex, null) : (false, measurementHex, "AMD VCEK ECDSA-P384 signature verification failed on SEV-SNP report.");
    }
}
