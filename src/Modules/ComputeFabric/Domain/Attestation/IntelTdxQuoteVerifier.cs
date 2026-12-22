using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace IntoChat.ComputeFabric.Domain.Attestation;

public static class IntelTdxQuoteVerifier
{
    public const uint TdxTeeType = 0x00000081;
    public const int QuoteHeaderBytes = 48;
    public const int TdReportBodyBytes = 584;
    public const ulong TdAttrDebugBit = 1UL << 0;
    public const ulong TdAttrSeptVeDisableBit = 1UL << 28;
    public const int BodyOffsetTdAttributes = QuoteHeaderBytes + 120;
    public const int BodyOffsetMrtd = QuoteHeaderBytes + 136;
    public const int BodyOffsetRtmr0 = QuoteHeaderBytes + 328;
    public const int BodyOffsetReportData = QuoteHeaderBytes + 520;
    public const int SignedQuotePrefixBytes = QuoteHeaderBytes + TdReportBodyBytes;

    public static (bool IsValid, string? LaunchMeasurementHex, string? FailureReason) VerifyTdxQuote(
        ReadOnlySpan<byte> quoteBytes,
        byte[][] certChainDer,
        ReadOnlySpan<byte> expectedReportData64,
        IReadOnlySet<string> trustedLaunchMeasurementsHex,
        IReadOnlyList<byte[]> trustedIntelRootCaDer,
        DateTimeOffset validationUtc)
    {
        if (ValidateQuoteHeaderAndAttributes(quoteBytes) is { } attrError)
        {
            return (false, null, attrError);
        }

        var mrtdHex = Convert.ToHexStringLower(quoteBytes.Slice(BodyOffsetMrtd, 48));
        if (!trustedLaunchMeasurementsHex.Contains(mrtdHex))
        {
            return (false, mrtdHex, $"Intel TDX MRTD '{mrtdHex}' is not in the pinned Sovereign OS Confidential UKI measurement allowlist.");
        }

        if (!CryptographicOperations.FixedTimeEquals(quoteBytes.Slice(BodyOffsetReportData, 64), expectedReportData64))
        {
            return (false, mrtdHex, "Intel TDX REPORTDATA does not match expected SHA-512(serverSpki || gpuQuoteHash || nonce32) binding.");
        }

        return VerifyQuoteSignature(quoteBytes, mrtdHex, certChainDer, trustedIntelRootCaDer, validationUtc);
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
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(2, 2), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), TdxTeeType);
        BinaryPrimitives.WriteUInt64LittleEndian(buf.AsSpan(BodyOffsetTdAttributes, 8), tdAttributes);
        mrtd48.CopyTo(buf.AsSpan(BodyOffsetMrtd, 48));
        reportData64.CopyTo(buf.AsSpan(BodyOffsetReportData, 64));

        var sig = pckAttestationKey.SignData(buf.AsSpan(0, SignedQuotePrefixBytes), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(SignedQuotePrefixBytes, 4), (uint)sig.Length);
        sig.CopyTo(buf.AsSpan(SignedQuotePrefixBytes + 4, 64));
        return buf;
    }

    private static string? ValidateQuoteHeaderAndAttributes(ReadOnlySpan<byte> quoteBytes)
    {
        if (quoteBytes.Length < SignedQuotePrefixBytes + 4 + 64)
        {
            return $"Intel TDX quote is truncated ({quoteBytes.Length} bytes).";
        }

        var version = BinaryPrimitives.ReadUInt16LittleEndian(quoteBytes[..2]);
        var teeType = BinaryPrimitives.ReadUInt32LittleEndian(quoteBytes.Slice(4, 4));
        if (version is not (4 or 5) || teeType != TdxTeeType)
        {
            return $"Unsupported Intel TDX quote header (version={version}, teeType=0x{teeType:X8}).";
        }

        var tdAttributes = BinaryPrimitives.ReadUInt64LittleEndian(quoteBytes.Slice(BodyOffsetTdAttributes, 8));
        if ((tdAttributes & TdAttrDebugBit) != 0)
        {
            return "Intel TDX quote rejected: TDATTRIBUTES.DEBUG bit (bit 0) is enabled!";
        }

        return (tdAttributes & TdAttrSeptVeDisableBit) == 0
            ? "Intel TDX quote rejected: TDATTRIBUTES.SEPT_VE_DISABLE (bit 28) is not enforced!"
            : null;
    }

    private static (bool IsValid, string? LaunchMeasurementHex, string? FailureReason) VerifyQuoteSignature(
        ReadOnlySpan<byte> quoteBytes, string mrtdHex, byte[][] certChainDer, IReadOnlyList<byte[]> trustedIntelRootCaDer, DateTimeOffset validationUtc)
    {
        var chainCheck = DualSiliconAttestationVerifier.VerifyPinnedX509Chain(certChainDer, trustedIntelRootCaDer, validationUtc, "Intel TDX PCK");
        if (!chainCheck.Valid || chainCheck.LeafCert is null) { return (false, mrtdHex, chainCheck.Error ?? "Intel TDX certificate chain validation failed."); }
        using var leafCert = chainCheck.LeafCert;
        using var ecdsa = leafCert.GetECDsaPublicKey();
        if (ecdsa is null) { return (false, mrtdHex, "Intel TDX leaf attestation certificate does not carry an ECDSA P-256 public key."); }

        var sigLen = (int)BinaryPrimitives.ReadUInt32LittleEndian(quoteBytes.Slice(SignedQuotePrefixBytes, 4));
        if (sigLen != 64 || quoteBytes.Length < SignedQuotePrefixBytes + 4 + sigLen) { return (false, mrtdHex, "Intel TDX ECDSA-P256 quote signature length is malformed."); }
        var ok = ecdsa.VerifyData(quoteBytes[..SignedQuotePrefixBytes], quoteBytes.Slice(SignedQuotePrefixBytes + 4, 64), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return ok ? (true, mrtdHex, null) : (false, mrtdHex, "Intel TDX ECDSA-P256 quote signature verification failed.");
    }
}
