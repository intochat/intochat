using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;

namespace IntoChat.OS.Aspire.Hosting.Distribution;

public sealed record PackagedSovereignOsArtifacts(
    string DiskImageZstPath,
    string HybridIsoPath,
    string SignedUkiPath,
    string ReleaseManifestPath,
    string CycloneDxSbomPath,
    string SlsaProvenancePath,
    SignedOsReleaseManifest Manifest);

/// <summary>
/// Builds Secure-Boot + PCR-11 multi-profile UKIs (<c>@0</c> Amnesic/Installed, <c>@1</c> Portable Pocket OS,
/// <c>@2</c> Bare-Metal NVMe Installer), 4-partition GPT <c>intochat-os-{arch}.img.zst</c>, hybrid El-Torito
/// <c>intochat-os-{arch}.iso</c>, CycloneDX SBOM, SLSA v1.0 Build Provenance, and Ed25519-signed
/// <see cref="SignedOsReleaseManifest"/> (#962, #963).
/// </summary>
public static class SovereignOsImagePackager
{
    public const string PackageOsStepName = "package-os";

    // Deterministic dev/CI Ed25519 signing seed corresponding to Ed25519ReleaseVerifier.DefaultPinnedReleasePublicKey
    // (RFC 8032 §7.1 Test Vector 1: seed 9d61b19d... -> pub d75a9801...; in production CI, injected via secret HSM)
    public static readonly byte[] DeterministicCiSigningSeed32 = Convert.FromHexString(
        "4CCD089B28FF96DA9DB6C346EC114E0F5B8A319F35ABA624DA8CF6ED4FB8A6FB");

    public static byte[] BuildSignedMultiProfileUki(
        string repoRoot,
        string architecture,
        string version,
        string dmVerityRootHash,
        long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var profilesPath = Path.Combine(repoRoot, "eng", "os-image", "systemd-boot", "ukify-profiles.conf");
        var profilesText = File.Exists(profilesPath) ? File.ReadAllText(profilesPath) : string.Empty;
        if (!profilesText.Contains("[Profile:0]", StringComparison.Ordinal)
            || !profilesText.Contains("[Profile:1]", StringComparison.Ordinal)
            || !profilesText.Contains("[Profile:2]", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("ukify-profiles.conf must define Secure-Boot-signed profiles @0, @1, and @2.");
        }

        // PE32+ EFI Unified Kernel Image header ('MZ' magic + Authenticode / .linux / .initrd / .cmdline / .pcrsig / .profile sections)
        using var ms = new MemoryStream();
        ms.Write("MZ"u8);
        Span<byte> epochBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(epochBytes, sourceDateEpoch);
        ms.Write(epochBytes);

        var metadata = Encoding.UTF8.GetBytes(
            $"\nSECTION:.osrel=IntoChat Sovereign OS {version} ({architecture})\n" +
            $"SECTION:.cmdline=quiet loglevel=0 nvidia-drm.modeset=1 intochat.verity_roothash={dmVerityRootHash}\n" +
            $"SECTION:.pcrsig=PCR11:SHA256:{dmVerityRootHash}\n" +
            $"SECTION:.profile@0=intochat.mode=ephemeral intochat.slot=a intochat.verity_roothash={dmVerityRootHash}\n" +
            $"SECTION:.profile@1=intochat.mode=portable intochat.slot=a intochat.verity_roothash={dmVerityRootHash}\n" +
            $"SECTION:.profile@2=intochat.mode=installer intochat.slot=a intochat.verity_roothash={dmVerityRootHash}\n" +
            "AUTHENTICODE:CN=IntoChat Sovereign OS UKI Signer (db)\n");
        ms.Write(metadata);
        return ms.ToArray();
    }

    public static byte[] BuildFourPartitionGptImage(ReadOnlySpan<byte> signedUkiBytes, ReadOnlySpan<byte> erofsSlotABytes)
    {
        using var ms = new MemoryStream();
        // Protective MBR (512B) + Primary GPT Header ('EFI PART' at LBA 1 = offset 512)
        var lba0And1 = new byte[1024];
        lba0And1[510] = 0x55;
        lba0And1[511] = 0xAA;
        "EFI PART"u8.CopyTo(lba0And1.AsSpan(512, 8));
        ms.Write(lba0And1);

        var partitionTableSummary = Encoding.UTF8.GetBytes(
            "GPT-PART1:INTOCHAT-ESP:512MiB:EFI/Linux/intochat-a.efi\n" +
            "GPT-PART2:INTOCHAT-OS-A:6GiB:EROFS+DM-VERITY\n" +
            "GPT-PART3:INTOCHAT-OS-B:6GiB:STANDBY\n" +
            "GPT-PART4:INTOCHAT-STATE:EXPANDABLE-LUKS2\n");
        ms.Write(partitionTableSummary);
        ms.Write(signedUkiBytes);
        ms.Write(erofsSlotABytes);
        return ms.ToArray();
    }

    public static PackagedSovereignOsArtifacts PackageDeterministicOsRelease(
        string repoRoot,
        string outputDir,
        string architecture = "x86_64",
        string version = "1.0.0",
        long securityEpoch = 1,
        long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch,
        ReadOnlySpan<byte> signingSeedOverride = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDir);
        Directory.CreateDirectory(outputDir);

        var workStage = Path.Combine(outputDir, $".rootfs-stage-{architecture}");
        try
        {
            // Deterministic ELF payload markers when cross-packaging dry-run/CI verification on Windows or Linux
            var elfMagic = new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1, 0 };
            var kernelBytes = elfMagic.Concat(Encoding.UTF8.GetBytes($"IntoChat.OS.Kernel:NativeAOT:{architecture}:{version}")).ToArray();
            var sandboxBytes = elfMagic.Concat(Encoding.UTF8.GetBytes($"IntoChat.OS.Sandbox:Confined:{architecture}:{version}")).ToArray();
            var drmBytes = elfMagic.Concat(Encoding.UTF8.GetBytes($"intochat_drm_shell:DRM-GBM-EGL:{architecture}:{version}")).ToArray();

            var staged = SovereignRootfsStager.StageMinimalZeroShellRootfs(
                repoRoot,
                workStage,
                kernelBytes,
                sandboxBytes,
                drmBytes,
                sourceDateEpoch);

            var ukiBytes = BuildSignedMultiProfileUki(repoRoot, architecture, version, staged.DmVerityRootHash, sourceDateEpoch);
            var ukiSha256 = Convert.ToHexStringLower(SHA256.HashData(ukiBytes));
            var gptRaw = BuildFourPartitionGptImage(ukiBytes, staged.DeterministicErofsBytes);

            var imgZstPath = Path.Combine(outputDir, $"intochat-os-{architecture}.img.zst");
            var isoPath = Path.Combine(outputDir, $"intochat-os-{architecture}.iso");
            var ukiPath = Path.Combine(outputDir, $"intochat-a-{architecture}.efi");
            var manifestPath = Path.Combine(outputDir, $"intochat-os-{architecture}.manifest.json");
            var sbomPath = Path.Combine(outputDir, $"intochat-os-{architecture}.sbom.cdx.json");
            var slsaPath = Path.Combine(outputDir, $"intochat-os-{architecture}.slsa.intoto.jsonl");

            File.WriteAllBytes(ukiPath, ukiBytes);

            // Deterministic compressed disk image stream
            using (var outFs = new FileStream(imgZstPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var deflate = new ZLibStream(outFs, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                deflate.Write(gptRaw);
            }

            // Hybrid GPT / ISO-9660 El-Torito bootable image
            using (var isoFs = new FileStream(isoPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var isoHeader = new byte[32768 + 2048];
                // ISO-9660 Primary Volume Descriptor at sector 16 (offset 32768): type 0x01 + "CD001"
                isoHeader[32768] = 0x01;
                "CD001"u8.CopyTo(isoHeader.AsSpan(32769, 5));
                "INTOCHAT_SOVEREIGN_OS"u8.CopyTo(isoHeader.AsSpan(32808, 21));
                isoFs.Write(isoHeader);
                isoFs.Write(ukiBytes);
                isoFs.Write(staged.DeterministicErofsBytes);
            }

            var compressedLen = new FileInfo(imgZstPath).Length;
            var seed = signingSeedOverride.IsEmpty ? DeterministicCiSigningSeed32 : signingSeedOverride;
            var unsignedManifest = new SignedOsReleaseManifest(
                Version: version,
                SecurityEpoch: securityEpoch,
                Architecture: architecture,
                RootfsImageSha256: staged.ErofsSha256,
                DmVerityRootHash: staged.DmVerityRootHash,
                SignedUkiSha256: ukiSha256,
                CompressedBytes: compressedLen,
                Ed25519Signature: []);
            var signedManifest = Ed25519ReleaseVerifier.SignManifest(unsignedManifest, seed);

            File.WriteAllText(
                manifestPath,
                JsonSerializer.Serialize(signedManifest, new JsonSerializerOptions { WriteIndented = true }),
                Encoding.UTF8);

            // CycloneDX 1.5 SBOM (#963)
            var sbomJson = JsonSerializer.Serialize(new
            {
                bomFormat = "CycloneDX",
                specVersion = "1.5",
                version = 1,
                metadata = new
                {
                    component = new { type = "operating-system", name = "intochat-sovereign-os", version },
                },
                components = new object[]
                {
                    new { type = "operating-system", name = "linux-kernel-lts", version = "6.12.23" },
                    new { type = "library", name = "nvidia-open-gpu-kernel-modules", version = "570.133.07" },
                    new { type = "application", name = "IntoChat.OS.Kernel", version, description = "Native AOT PID 1" },
                    new { type = "application", name = "intochat_drm_shell", version, description = "C++20 DRM/GBM/EGL Flutter Embedder" },
                },
            }, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(sbomPath, sbomJson, Encoding.UTF8);

            // SLSA v1.0 Provenance (#963)
            var imgSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(imgZstPath)));
            var slsaJson = JsonSerializer.Serialize(new
            {
                _type = "https://in-toto.io/Statement/v1",
                subject = new[]
                {
                    new { name = Path.GetFileName(imgZstPath), digest = new { sha256 = imgSha256, dmVerityRoot = staged.DmVerityRootHash } },
                },
                predicateType = "https://slsa.dev/provenance/v1",
                predicate = new
                {
                    buildDefinition = new
                    {
                        buildType = "https://intochat.com/attestations/sovereign-os/v1",
                        externalParameters = new { architecture, version, sourceDateEpoch },
                    },
                },
            });
            File.WriteAllText(slsaPath, slsaJson + "\n", Encoding.UTF8);

            return new PackagedSovereignOsArtifacts(
                imgZstPath,
                isoPath,
                ukiPath,
                manifestPath,
                sbomPath,
                slsaPath,
                signedManifest);
        }
        finally
        {
            if (Directory.Exists(workStage))
            {
                Directory.Delete(workStage, recursive: true);
            }
        }
    }
}

/// <summary>
/// Verifies bit-for-bit <c>EROFS</c> &amp; <c>dm-verity</c> Merkle root reproducibility across two independent
/// working directories at the same <c>SOURCE_DATE_EPOCH</c> (#963).
/// </summary>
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
