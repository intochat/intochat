using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace IntoChat.ComputeFabric.Domain.Attestation;

/// <summary>
/// Intel TDX (<c>/dev/tdx_guest</c> DCAP TD Quote v4/v5) CPU attestation verifier (#977):
/// <list type="bullet">
/// <item>Validates Quote v4/v5 header (<c>version in {4, 5}</c>, <c>teeType == 0x00000081</c> TDX).</item>
/// <item>Validates 584-byte TD Report10 body: <c>TDATTRIBUTES.DEBUG == 0</c> (bit 0) and <c>SEPT_VE_DISABLE == 1</c> (bit 28).</item>
/// <item>Verifies <c>MRTD</c> (48 bytes) is in <paramref name="trustedLaunchMeasurementsHex"/> and <c>REPORTDATA</c> (64 bytes) equals <paramref name="expectedReportData64"/>.</item>
/// <item>Verifies the <c>PCK -&gt; Intermediate -&gt; Intel TDX Root CA</c> X.509 chain against pinned Intel roots and verifies the ECDSA-P256 quote signature.</item>
/// </list>
/// </summary>
public static class IntelTdxQuoteVerifier
{
    public const uint TdxTeeType = 0x00000081;
    public const int QuoteHeaderBytes = 48;
    public const int TdReportBodyBytes = 584;
    public const ulong TdAttrDebugBit = 1UL << 0;
    public const ulong TdAttrSeptVeDisableBit = 1UL << 28;

    // Offsets inside the 584-byte TD10 Report Body (following the 48-byte Quote v4 Header):
    // 0..16: TEE_TCB_SVN (16B)
    // 16..64: MRSEAM (48B)
    // 64..112: MRSIGNERSEAM (48B)
    // 112..120: SEAMATTRIBUTES (8B)
    // 120..128: TDATTRIBUTES (8B)
    // 128..136: XFAM (8B)
    // 136..184: MRTD (48B)
    // 184..232: MRCONFIGID (48B)
    // 232..280: MROWNER (48B)
    // 280..328: MROWNERCONFIG (48B)
    // 328..376: RTMR0 (48B)
    // 376..520: RTMR1..3 (144B)
    // 520..584: REPORTDATA (64B)
    public const int BodyOffsetTdAttributes = QuoteHeaderBytes + 120;
    public const int BodyOffsetMrtd = QuoteHeaderBytes + 136;
    public const int BodyOffsetRtmr0 = QuoteHeaderBytes + 328;
    public const int BodyOffsetReportData = QuoteHeaderBytes + 520;
    public const int SignedQuotePrefixBytes = QuoteHeaderBytes + TdReportBodyBytes; // 632 bytes

    public static (bool IsValid, string? LaunchMeasurementHex, string? FailureReason) VerifyTdxQuote(
        ReadOnlySpan<byte> quoteBytes,
        byte[][] certChainDer,
        ReadOnlySpan<byte> expectedReportData64,
        IReadOnlySet<string> trustedLaunchMeasurementsHex,
        IReadOnlyList<byte[]> trustedIntelRootCaDer,
        DateTimeOffset validationUtc)
    {
        if (quoteBytes.Length < SignedQuotePrefixBytes + 4 + 64)
        {
            return (false, null, $"Intel TDX quote is truncated ({quoteBytes.Length} bytes).");
        }

        var version = BinaryPrimitives.ReadUInt16LittleEndian(quoteBytes[..2]);
        var teeType = BinaryPrimitives.ReadUInt32LittleEndian(quoteBytes.Slice(4, 4));
        if (version is not (4 or 5) || teeType != TdxTeeType)
        {
            return (false, null, $"Unsupported Intel TDX quote header (version={version}, teeType=0x{teeType:X8}).");
        }

        var tdAttributes = BinaryPrimitives.ReadUInt64LittleEndian(quoteBytes.Slice(BodyOffsetTdAttributes, 8));
        if ((tdAttributes & TdAttrDebugBit) != 0)
        {
            return (false, null, "Intel TDX quote rejected: TDATTRIBUTES.DEBUG bit (bit 0) is enabled!");
        }

        if ((tdAttributes & TdAttrSeptVeDisableBit) == 0)
        {
            return (false, null, "Intel TDX quote rejected: TDATTRIBUTES.SEPT_VE_DISABLE (bit 28) is not enforced!");
        }

        var mrtdHex = Convert.ToHexStringLower(quoteBytes.Slice(BodyOffsetMrtd, 48));
        if (!trustedLaunchMeasurementsHex.Contains(mrtdHex))
        {
            return (false, mrtdHex, $"Intel TDX MRTD '{mrtdHex}' is not in the pinned Sovereign OS Confidential UKI measurement allowlist.");
        }

        var reportData = quoteBytes.Slice(BodyOffsetReportData, 64);
        if (!CryptographicOperations.FixedTimeEquals(reportData, expectedReportData64))
        {
            return (false, mrtdHex, "Intel TDX REPORTDATA does not match expected SHA-512(serverSpki || gpuQuoteHash || nonce32) binding.");
        }

        var chainCheck = DualSiliconAttestationVerifier.VerifyPinnedX509Chain(
            certChainDer,
            trustedIntelRootCaDer,
            validationUtc,
            "Intel TDX PCK");
        if (!chainCheck.Valid || chainCheck.LeafCert is null)
        {
            return (false, mrtdHex, chainCheck.Error ?? "Intel TDX certificate chain validation failed.");
        }

        using var leafCert = chainCheck.LeafCert;
        using var ecdsa = leafCert.GetECDsaPublicKey();
        if (ecdsa is null)
        {
            return (false, mrtdHex, "Intel TDX leaf attestation certificate does not carry an ECDSA P-256 public key.");
        }

        var sigLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(quoteBytes.Slice(SignedQuotePrefixBytes, 4));
        if (sigLen != 64 || quoteBytes.Length < SignedQuotePrefixBytes + 4 + sigLen)
        {
            return (false, mrtdHex, "Intel TDX ECDSA-P256 quote signature length is malformed.");
        }

        var signedRegion = quoteBytes[..SignedQuotePrefixBytes];
        var ieeeSig = quoteBytes.Slice(SignedQuotePrefixBytes + 4, 64);
        if (!ecdsa.VerifyData(signedRegion, ieeeSig, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
        {
            return (false, mrtdHex, "Intel TDX ECDSA-P256 quote signature verification failed.");
        }

        return (true, mrtdHex, null);
    }

    public static byte[] BuildSignedTdxQuoteV4(
        ECDsa pckAttestationKey,
        ulong tdAttributes,
        ReadOnlySpan<byte> mrtd48,
        ReadOnlySpan<byte> reportData64,
        ushort version = 4)
    {
        ArgumentNullException.ThrowIfNull(pckAttestationKey);
        if (mrtd48.Length != 48 || reportData64.Length != 64)
        {
            throw new ArgumentException("TDX quote builder requires 48-byte MRTD and 64-byte REPORTDATA.");
        }

        var buf = new byte[SignedQuotePrefixBytes + 4 + 64];
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(0, 2), version);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), 2); // ECDSA-256-with-P256
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), TdxTeeType);

        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(BodyOffsetTdAttributes, 8), tdAttributes);
        mrtd48.CopyTo(buf.AsSpan(BodyOffsetMrtd, 48));
        reportData64.CopyTo(buf.AsSpan(BodyOffsetReportData, 64));

        var sig = pckAttestationKey.SignData(
            buf.AsSpan(0, SignedQuotePrefixBytes),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(SignedQuotePrefixBytes, 4), (uint)sig.Length);
        sig.CopyTo(buf.AsSpan(SignedQuotePrefixBytes + 4, 64));
        return buf;
    }
}
