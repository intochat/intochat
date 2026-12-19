using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.ComputeFabric.Domain.Attestation;

internal static class NvidiaSpdmAndX509Verifier
{
    public static (bool Valid, string? Error) VerifyNvidiaGpuSpdmQuote(
        ConfidentialEnclaveQuoteBundle bundle,
        ReadOnlySpan<byte> expectedNonce32,
        SiliconAttestationPolicy policy,
        DateTimeOffset now)
    {
        if (bundle.GpuTeeKind is not (ConfidentialTeeKinds.NvidiaCcH200 or ConfidentialTeeKinds.NvidiaCcB200))
        {
            return (false, $"Unsupported NVIDIA Confidential Computing GPU SKU '{bundle.GpuTeeKind}'.");
        }

        var quote = bundle.GpuSpdmMeasurementQuote;
        if (ValidateSpdmHeaderAndFlags(quote, expectedNonce32, policy.TrustedNvidiaRimMeasurementsHex) is { } err)
        {
            return (false, err);
        }

        var sigLen = BinaryPrimitives.ReadUInt16LittleEndian(quote.AsSpan(70, 2));
        if (quote.Length < 72 + sigLen)
        {
            return (false, "Truncated NVIDIA GPU SPDM ECDSA-P384 signature.");
        }

        return VerifySpdmSignature(quote, sigLen, bundle.GpuCertChainDer, policy.TrustedNvidiaGpuRootsDer, now);
    }

    public static (bool Valid, X509Certificate2? LeafCert, string? Error) VerifyPinnedX509Chain(
        byte[][]? certChainDer, IReadOnlyList<byte[]> pinnedRootsDer, DateTimeOffset validationUtc, string label)
    {
        if (certChainDer is null || certChainDer.Length == 0) { return (false, null, $"{label} certificate chain is empty."); }
        if (pinnedRootsDer is null || pinnedRootsDer.Count == 0) { return (false, null, $"{label} pinned silicon root CA list is empty."); }

        X509Certificate2? leaf = null;
        using var chain = new X509Chain();
        try
        {
            leaf = X509CertificateLoader.LoadCertificate(certChainDer[0]);
            ConfigurePinnedChain(chain, certChainDer, pinnedRootsDer, validationUtc);
            if (!chain.Build(leaf))
            {
                var statusMsg = string.Join("; ", chain.ChainStatus.Select(static s => $"{s.Status}: {s.StatusInformation?.Trim()}"));
                leaf.Dispose();
                return (false, null, $"{label} X.509 silicon chain validation failed: {statusMsg}");
            }

            return (true, leaf, null);
        }
        catch (CryptographicException ex) { leaf?.Dispose(); return (false, null, $"{label} certificate parsing failed: {ex.Message}"); }
        finally { DisposeChainStores(chain); }
    }

    private static void DisposeChainStores(X509Chain chain)
    {
        foreach (var extra in chain.ChainPolicy.ExtraStore) { extra.Dispose(); }
        foreach (var root in chain.ChainPolicy.CustomTrustStore) { root.Dispose(); }
    }

    private static string? ValidateSpdmHeaderAndFlags(
        byte[]? quote,
        ReadOnlySpan<byte> expectedNonce32,
        IReadOnlySet<string> trustedRimHex)
    {
        if (quote is null || quote.Length < 72 || !quote.AsSpan(0, 4).SequenceEqual("NVCC"u8) || quote[4] != 1)
        {
            return "Malformed NVIDIA Confidential Computing SPDM measurement quote.";
        }

        var flags = quote[5];
        if ((flags & 0x01) == 0) { return "NVIDIA GPU SPDM quote rejected: Confidential Compute mode is OFF."; }
        if ((flags & 0x02) == 0) { return "NVIDIA GPU SPDM quote rejected: GPU DevTools mode is ON!"; }
        if ((flags & 0x04) == 0) { return "NVIDIA GPU SPDM quote rejected: PCIe IDE encryption is inactive."; }

        if (!CryptographicOperations.FixedTimeEquals(quote.AsSpan(6, 32), expectedNonce32))
        {
            return "NVIDIA GPU SPDM quote challenge nonce mismatch (stale or replayed GPU quote).";
        }

        var rimHex = Convert.ToHexStringLower(quote.AsSpan(38, 32));
        return trustedRimHex.Count > 0 && !trustedRimHex.Contains(rimHex)
            ? $"NVIDIA GPU RIM firmware measurement '{rimHex}' is not in the pinned Hopper/Blackwell RIM manifest."
            : null;
    }

    private static (bool Valid, string? Error) VerifySpdmSignature(
        byte[] quote,
        ushort sigLen,
        byte[][]? certChainDer,
        IReadOnlyList<byte[]> trustedRoots,
        DateTimeOffset now)
    {
        var chain = VerifyPinnedX509Chain(certChainDer, trustedRoots, now, "NVIDIA GPU Attestation");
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

        return ecdsa.VerifyData(quote.AsSpan(0, 70), quote.AsSpan(72, sigLen), HashAlgorithmName.SHA384, DSASignatureFormat.Rfc3279DerSequence)
            ? (true, null)
            : (false, "NVIDIA GPU SPDM ECDSA-P384 signature verification failed.");
    }

    private static void ConfigurePinnedChain(
        X509Chain chain,
        byte[][] certChainDer,
        IReadOnlyList<byte[]> pinnedRootsDer,
        DateTimeOffset validationUtc)
    {
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.VerificationTimeIgnored = false;
        chain.ChainPolicy.VerificationTime = validationUtc.UtcDateTime;
        for (var i = 1; i < certChainDer.Length; i++)
        {
            _ = chain.ChainPolicy.ExtraStore.Add(X509CertificateLoader.LoadCertificate(certChainDer[i]));
        }

        foreach (var rootBytes in pinnedRootsDer)
        {
            _ = chain.ChainPolicy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificate(rootBytes));
        }
    }
}
