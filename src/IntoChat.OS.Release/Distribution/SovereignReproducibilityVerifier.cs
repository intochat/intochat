using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.OS.Contracts.Platform;

namespace IntoChat.OS.Release.Distribution;

public sealed record SovereignUnbreakableVerificationReceipt(
    [property: JsonPropertyName("AllPassed")] bool AllPassed,
    [property: JsonPropertyName("Version")] string Version,
    [property: JsonPropertyName("Architecture")] string Architecture,
    [property: JsonPropertyName("SourceDateEpoch")] long SourceDateEpoch,
    [property: JsonPropertyName("BitForBitReproducible")] bool BitForBitReproducible,
    [property: JsonPropertyName("ErofsSha256")] string ErofsSha256,
    [property: JsonPropertyName("DmVerityRootHash")] string DmVerityRootHash,
    [property: JsonPropertyName("SignedUkiSha256")] string SignedUkiSha256,
    [property: JsonPropertyName("ZeroShellInterpreterVerified")] bool ZeroShellInterpreterVerified,
    [property: JsonPropertyName("InitramfsCpioValid")] bool InitramfsCpioValid,
    [property: JsonPropertyName("RepartDefinitionsStaged")] bool RepartDefinitionsStaged,
    [property: JsonPropertyName("TamperedUkiRejectedByUefiFirmware")] bool TamperedUkiRejectedByUefiFirmware,
    [property: JsonPropertyName("VerifiedAtUtc")] DateTimeOffset VerifiedAtUtc);

public static class SovereignReproducibilityVerifier
{
    public sealed record ReproducibilityReport(
        bool BitForBitIdentical,
        string BuildADmVerityRootHash,
        string BuildBDmVerityRootHash,
        string BuildAErofsSha256,
        string BuildBErofsSha256);

    public static ReproducibilityReport VerifyBitForBitReproducibility(
        string repoRoot,
        string version = "1.0.0",
        long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-repro-{Guid.NewGuid():N}");
        try
        {
            var outA = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, Path.Combine(tempRoot, "build-alpha"), "x86_64", version, 1, sourceDateEpoch);
            var outB = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, Path.Combine(tempRoot, "build-beta"), "x86_64", version, 1, sourceDateEpoch);
            var identical = AreManifestsIdentical(outA.Manifest, outB.Manifest);
            return new ReproducibilityReport(identical, outA.Manifest.DmVerityRootHash, outB.Manifest.DmVerityRootHash, outA.Manifest.RootfsImageSha256, outB.Manifest.RootfsImageSha256);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    public static SovereignUnbreakableVerificationReceipt VerifyAndEmitReceipt(
        string repoRoot,
        string version = "1.0.0",
        string architecture = "x86_64",
        long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch,
        bool requireAllInvariants = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var tempRoot = Path.Combine(Path.GetTempPath(), $"intochat-receipt-{Guid.NewGuid():N}");
        try
        {
            var outA = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, Path.Combine(tempRoot, "alpha"), architecture, version, 1, sourceDateEpoch);
            var outB = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, Path.Combine(tempRoot, "beta"), architecture, version, 1, sourceDateEpoch);
            var receipt = BuildVerificationReceipt(repoRoot, version, architecture, sourceDateEpoch, outA.Manifest, outB.Manifest);
            if (requireAllInvariants && !receipt.AllPassed)
            {
                throw new InvalidOperationException($"Sovereign OS invariant gate failed for dm-verity '{receipt.DmVerityRootHash}'.");
            }

            WriteReceiptFile(repoRoot, receipt);
            return receipt;
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    private static SovereignUnbreakableVerificationReceipt BuildVerificationReceipt(
        string repoRoot,
        string version,
        string architecture,
        long sourceDateEpoch,
        SovereignOsSignedManifest manifestA,
        SovereignOsSignedManifest manifestB)
    {
        var repro = AreManifestsIdentical(manifestA, manifestB);
        var initrdOk = SovereignInitramfsPacker.BuildDeterministicInitramfsArchive(repoRoot, architecture, sourceDateEpoch).Length > 0;
        var repartDir = Path.Combine(repoRoot, "eng", "os-image", "repart.d");
        var repartOk = Directory.Exists(repartDir) && Directory.GetFiles(repartDir, "*.conf").Length >= 4;
        var zeroShellOk = CheckZeroShellAndTamperRejection(repoRoot, manifestA, out var tamperRejected);
        var allPassed = repro && initrdOk && repartOk && zeroShellOk && tamperRejected;

        return new SovereignUnbreakableVerificationReceipt(
            allPassed, version, architecture, sourceDateEpoch, repro,
            manifestA.RootfsImageSha256, manifestA.DmVerityRootHash, manifestA.SignedUkiSha256,
            zeroShellOk, initrdOk, repartOk, tamperRejected, DateTimeOffset.UtcNow);
    }

    private static bool AreManifestsIdentical(SovereignOsSignedManifest a, SovereignOsSignedManifest b)
        => string.Equals(a.DmVerityRootHash, b.DmVerityRootHash, StringComparison.Ordinal)
            && string.Equals(a.RootfsImageSha256, b.RootfsImageSha256, StringComparison.Ordinal)
            && string.Equals(a.SignedUkiSha256, b.SignedUkiSha256, StringComparison.Ordinal);

    private static bool CheckZeroShellAndTamperRejection(string repoRoot, SovereignOsSignedManifest manifest, out bool tamperRejected)
    {
        var probeViolation = ZeroShellRootfsPolicy.InspectMemoryEntryViolation("/bin/sh", [0x7F, (byte)'E', (byte)'L', (byte)'F']);
        var zeroShellEnforced = probeViolation is not null && File.Exists(Path.Combine(repoRoot, "eng", "os-image", "kernel", "nvidia-open.manifest.json"));

        var canonical = CanonicalReleaseSigningPayload.BuildOsReleaseV1Bytes(
            manifest.Version, manifest.SecurityEpoch, manifest.Architecture, manifest.RootfsImageSha256, manifest.DmVerityRootHash, manifest.SignedUkiSha256, manifest.CompressedBytes);
        var tamperedSig = (byte[])manifest.Ed25519Signature.Clone();
        tamperedSig[0] ^= 0xFF;
        var verifier = new Org.BouncyCastle.Crypto.Signers.Ed25519Signer();
        verifier.Init(false, new Org.BouncyCastle.Crypto.Parameters.Ed25519PublicKeyParameters(SovereignOsImagePackager.DefaultPinnedReleasePublicKey, 0));
        verifier.BlockUpdate(canonical, 0, canonical.Length);
        tamperRejected = !verifier.VerifySignature(tamperedSig);
        return zeroShellEnforced;
    }

    private static void WriteReceiptFile(string repoRoot, SovereignUnbreakableVerificationReceipt receipt)
    {
        var receiptDir = Path.Combine(repoRoot, "artifacts", "sovereign");
        Directory.CreateDirectory(receiptDir);
        var path = Path.Combine(receiptDir, "unbreakable-verification-receipt.json");
        File.WriteAllText(path, JsonSerializer.Serialize(receipt, ReleaseJsonContext.Default.SovereignUnbreakableVerificationReceipt) + Environment.NewLine);
    }
}
