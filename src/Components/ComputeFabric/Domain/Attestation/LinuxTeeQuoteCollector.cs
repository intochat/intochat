using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.ComputeFabric.Domain.Attestation;

public sealed record NvidiaConfComputeStatus(
    bool CcFeatureEnabled,
    bool DevToolsModeOff,
    bool PcieIdeEncryptionActive,
    string GpuTeeKind,
    byte[] SignedSpdmQuote,
    byte[][] CertChainDer);

public interface ICpuTeeHardwareDevice
{
    string CpuTeeKind { get; }
    bool IsAvailable { get; }
    (byte[] AttestationReport, byte[][] CertChainDer) GetExtendedReport(ReadOnlySpan<byte> reportData64);
}

public interface INvidiaConfComputeProbe
{
    NvidiaConfComputeStatus QueryConfComputeAndSpdmQuote(ReadOnlySpan<byte> challengeNonce32);
}

/// <summary>
/// Enclave-side hardware quote collector (<c>/dev/sev-guest</c> <c>SNP_GET_EXT_REPORT</c> or <c>/dev/tdx_guest</c>
/// + NVIDIA Hopper/Blackwell Confidential Computing <c>nvmlSystemGetConfComputeSettings</c> SPDM quote) (#975).
/// Binds <c>report_data[64] = SHA-512("intochat-tee-v1" || localServerMtlsSpki || SHA-256(gpuSpdmQuote) || challengeNonce32)</c>.
/// </summary>
public sealed class LinuxTeeQuoteCollector : IMeshAttestationProvider
{
    private readonly ICpuTeeHardwareDevice _cpuDevice;
    private readonly INvidiaConfComputeProbe _nvidiaProbe;
    private readonly byte[] _localServerMtlsSpki;
    private readonly string _expectedDmVerityRootHash;

    public LinuxTeeQuoteCollector(
        ICpuTeeHardwareDevice cpuDevice,
        INvidiaConfComputeProbe nvidiaProbe,
        byte[] localServerMtlsSpki,
        string expectedDmVerityRootHash)
    {
        ArgumentNullException.ThrowIfNull(cpuDevice);
        ArgumentNullException.ThrowIfNull(nvidiaProbe);
        if (localServerMtlsSpki is not { Length: > 0 })
        {
            throw new ArgumentException("Enclave mTLS SPKI public key is required.", nameof(localServerMtlsSpki));
        }

        if (string.IsNullOrWhiteSpace(expectedDmVerityRootHash) || expectedDmVerityRootHash.Length != 64)
        {
            throw new ArgumentException("ExpectedDmVerityRootHash must be a 64-character hex SHA-256 digest.", nameof(expectedDmVerityRootHash));
        }

        _cpuDevice = cpuDevice;
        _nvidiaProbe = nvidiaProbe;
        _localServerMtlsSpki = (byte[])localServerMtlsSpki.Clone();
        _expectedDmVerityRootHash = expectedDmVerityRootHash;

        ValidateEnclaveHardwareStartupOrThrow();
    }

    public static byte[] ComputeReportData64(
        ReadOnlySpan<byte> serverMtlsSpki,
        ReadOnlySpan<byte> gpuSpdmMeasurementQuote,
        ReadOnlySpan<byte> challengeNonce32)
    {
        if (challengeNonce32.Length != 32)
        {
            throw new ArgumentException("Attestation challenge nonce must be 32 bytes.", nameof(challengeNonce32));
        }

        var prefix = Encoding.UTF8.GetBytes(ConfidentialTeeKinds.ReportDataDomainPrefix);
        Span<byte> gpuHash = stackalloc byte[32];
        SHA256.HashData(gpuSpdmMeasurementQuote, gpuHash);

        var input = new byte[prefix.Length + serverMtlsSpki.Length + 32 + 32];
        var cursor = 0;
        prefix.CopyTo(input.AsSpan(cursor));
        cursor += prefix.Length;
        serverMtlsSpki.CopyTo(input.AsSpan(cursor));
        cursor += serverMtlsSpki.Length;
        gpuHash.CopyTo(input.AsSpan(cursor));
        cursor += 32;
        challengeNonce32.CopyTo(input.AsSpan(cursor));

        return SHA512.HashData(input);
    }

    public void ValidateEnclaveHardwareStartupOrThrow()
    {
        if (!_cpuDevice.IsAvailable)
        {
            throw new InvalidOperationException(
                $"ConfidentialCloudEnclave startup refused: hardware CPU TEE device '{_cpuDevice.CpuTeeKind}' (/dev/sev-guest or /dev/tdx_guest) is missing.");
        }

        Span<byte> startupNonce = stackalloc byte[32];
        RandomNumberGenerator.Fill(startupNonce);
        var gpu = _nvidiaProbe.QueryConfComputeAndSpdmQuote(startupNonce);
        if (!gpu.CcFeatureEnabled)
        {
            throw new InvalidOperationException(
                "ConfidentialCloudEnclave startup refused: NVML reports Confidential Compute feature is NOT enabled (NVML_CC_SYSTEM_FEATURE_DISABLED).");
        }

        if (!gpu.DevToolsModeOff)
        {
            throw new InvalidOperationException(
                "ConfidentialCloudEnclave startup refused: NVML reports GPU DevTools mode is ON (NVML_CC_SYSTEM_DEVTOOLS_MODE_ON).");
        }

        if (!gpu.PcieIdeEncryptionActive)
        {
            throw new InvalidOperationException(
                "ConfidentialCloudEnclave startup refused: PCIe IDE/link encryption between CPU TEE and NVIDIA GPU is inactive.");
        }
    }

    public Task<ConfidentialEnclaveQuoteBundle> CollectQuoteAsync(
        ConfidentialAttestationChallenge challenge,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        if (challenge.Nonce32 is not { Length: 32 })
        {
            throw new ArgumentException("Challenge Nonce32 must be 32 bytes.", nameof(challenge));
        }

        ct.ThrowIfCancellationRequested();

        var gpu = _nvidiaProbe.QueryConfComputeAndSpdmQuote(challenge.Nonce32);
        if (!gpu.CcFeatureEnabled || !gpu.DevToolsModeOff || !gpu.PcieIdeEncryptionActive)
        {
            throw new InvalidOperationException("NVIDIA Confidential Compute state degraded; refusing to issue enclave quote.");
        }

        var reportData64 = ComputeReportData64(_localServerMtlsSpki, gpu.SignedSpdmQuote, challenge.Nonce32);
        var (cpuReport, cpuChain) = _cpuDevice.GetExtendedReport(reportData64);

        var bundle = new ConfidentialEnclaveQuoteBundle(
            CpuTeeKind: _cpuDevice.CpuTeeKind,
            CpuAttestationReport: cpuReport,
            CpuCertChainDer: cpuChain,
            GpuTeeKind: gpu.GpuTeeKind,
            GpuSpdmMeasurementQuote: gpu.SignedSpdmQuote,
            GpuCertChainDer: gpu.CertChainDer,
            ExpectedDmVerityRootHash: _expectedDmVerityRootHash,
            BoundServerMtlsSpki: (byte[])_localServerMtlsSpki.Clone());

        return Task.FromResult(bundle);
    }

    /// <summary>
    /// Builds a spec-compliant 18-byte + payload NVIDIA SPDM 1.2 <c>MEASUREMENTS</c> quote signed by an ECDSA P-384 GPU leaf certificate:
    /// <c>Magic 'NVCC' (4B) | Version=1 (1B) | CcFlags (1B: bit0=CC_ON, bit1=DEVTOOLS_OFF, bit2=PCIE_IDE) | Nonce32 (32B) | RimDigest32 (32B) | SigLen (2B LE) | EcdsaP384Sig</c>.
    /// </summary>
    public static byte[] BuildSignedNvidiaSpdmQuote(
        ECDsa gpuAttestationLeafKey,
        bool ccEnabled,
        bool devToolsOff,
        bool pcieIdeActive,
        ReadOnlySpan<byte> challengeNonce32,
        ReadOnlySpan<byte> rimMeasurement32)
    {
        ArgumentNullException.ThrowIfNull(gpuAttestationLeafKey);
        if (challengeNonce32.Length != 32 || rimMeasurement32.Length != 32)
        {
            throw new ArgumentException("NVIDIA SPDM quote requires 32-byte nonce and 32-byte RIM digest.");
        }

        var body = new byte[4 + 1 + 1 + 32 + 32];
        "NVCC"u8.CopyTo(body.AsSpan(0, 4));
        body[4] = 1;
        byte flags = 0;
        if (ccEnabled) { flags |= 0x01; }
        if (devToolsOff) { flags |= 0x02; }
        if (pcieIdeActive) { flags |= 0x04; }
        body[5] = flags;
        challengeNonce32.CopyTo(body.AsSpan(6, 32));
        rimMeasurement32.CopyTo(body.AsSpan(38, 32));

        var sig = gpuAttestationLeafKey.SignData(body, HashAlgorithmName.SHA384, DSASignatureFormat.Rfc3279DerSequence);
        var full = new byte[body.Length + 2 + sig.Length];
        body.CopyTo(full, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(full.AsSpan(body.Length, 2), (ushort)sig.Length);
        sig.CopyTo(full.AsSpan(body.Length + 2));
        return full;
    }
}
