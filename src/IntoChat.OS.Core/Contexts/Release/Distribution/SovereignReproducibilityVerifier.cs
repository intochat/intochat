using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;

namespace IntoChat.OS.Release.Distribution;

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
        var dirA = Path.Combine(tempRoot, "build-alpha");
        var dirB = Path.Combine(tempRoot, "build-beta");

        try
        {
            var outA = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, dirA, "x86_64", version, 1, sourceDateEpoch);
            var outB = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, dirB, "x86_64", version, 1, sourceDateEpoch);

            var identical =
                string.Equals(outA.Manifest.DmVerityRootHash, outB.Manifest.DmVerityRootHash, StringComparison.Ordinal) &&
                string.Equals(outA.Manifest.RootfsImageSha256, outB.Manifest.RootfsImageSha256, StringComparison.Ordinal) &&
                string.Equals(outA.Manifest.SignedUkiSha256, outB.Manifest.SignedUkiSha256, StringComparison.Ordinal);

            return new ReproducibilityReport(
                BitForBitIdentical: identical,
                BuildADmVerityRootHash: outA.Manifest.DmVerityRootHash,
                BuildBDmVerityRootHash: outB.Manifest.DmVerityRootHash,
                BuildAErofsSha256: outA.Manifest.RootfsImageSha256,
                BuildBErofsSha256: outB.Manifest.RootfsImageSha256);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
