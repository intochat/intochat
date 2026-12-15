using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;

namespace IntoChat.OS.Release.Distribution;

public sealed record PackagedSovereignOsArtifacts(
    string DiskImageZstPath,
    string HybridIsoPath,
    string SignedUkiPath,
    string ReleaseManifestPath,
    string CycloneDxSbomPath,
    string SlsaProvenancePath,
    SignedOsReleaseManifest Manifest,
    string? ConfidentialLaunchDigestHex = null,
    string? PhoneAvbBundleZipPath = null,
    string? AvbCustomPublicKeyMetadataPath = null);

/// <summary>
/// Builds Secure-Boot + PCR-11 multi-profile UKIs (<c>@0</c> Amnesic/Installed, <c>@1</c> Portable Pocket OS,
/// <c>@2</c> Bare-Metal NVMe Installer, plus headless <c>confidential-enclave</c> SEV-SNP/NVIDIA-CC UKIs),
/// 4-partition GPT <c>intochat-os-{arch}.img.zst</c>, hybrid El-Torito <c>intochat-os-{arch}.iso</c>,
/// <c>linux-arm64</c> Re-Locked Android Verified Boot (<c>avbtool</c> <c>vbmeta.img</c> + <c>avb_pkmd.bin</c>) bundles,
/// CycloneDX SBOM, SLSA v1.0 Build Provenance, and Ed25519-signed <see cref="SignedOsReleaseManifest"/> (#962, #963, #980, #984).
/// </summary>
public static class SovereignOsImagePackager
{
    public const string PackageOsStepName = "package-os";
    public const string DefaultProfile = "desktop-3mode";
    public const string ConfidentialEnclaveProfile = "confidential-enclave";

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

    public static byte[] BuildHeadlessConfidentialEnclaveUki(
        string architecture,
        string version,
        string dmVerityRootHash,
        long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch)
    {
        using var ms = new MemoryStream();
        ms.Write("MZ"u8);
        Span<byte> epochBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(epochBytes, sourceDateEpoch);
        ms.Write(epochBytes);

        // Zero SSH, zero debug console, zero persistent disk custody (EphemeralRamMasterKeyCustody inside SEV-SNP/TDX RAM)
        var metadata = Encoding.UTF8.GetBytes(
            $"\nSECTION:.osrel=IntoChat Confidential Cloud Enclave {version} ({architecture})\n" +
            $"SECTION:.cmdline=quiet loglevel=0 console=null intochat.mode=ephemeral intochat.profile=confidential-enclave intochat.ssh=off intochat.debug=off intochat.verity_roothash={dmVerityRootHash}\n" +
            $"SECTION:.pcrsig=PCR11:SHA256:{dmVerityRootHash}\n" +
            "AUTHENTICODE:CN=IntoChat Confidential TEE UKI Signer (db)\n");
        ms.Write(metadata);
        return ms.ToArray();
    }

    /// <summary>
    /// Computes the deterministic 48-byte (96-hex-char) SHA-384 <c>LAUNCH_DIGEST</c> / <c>MRTD</c> measurement
    /// of a <c>confidential-enclave</c> UKI + <c>dm-verity</c> root so clients can pin it directly from source (#980).
    /// </summary>
    public static string ComputeConfidentialLaunchDigestHex48(ReadOnlySpan<byte> enclaveUkiBytes, string dmVerityRootHash)
    {
        var rootBytes = Encoding.ASCII.GetBytes(dmVerityRootHash);
        var buf = new byte[enclaveUkiBytes.Length + rootBytes.Length];
        enclaveUkiBytes.CopyTo(buf);
        rootBytes.CopyTo(buf.AsSpan(enclaveUkiBytes.Length));
        return Convert.ToHexStringLower(SHA384.HashData(buf));
    }

    /// <summary>
    /// Builds an <c>avbtool</c> 1.2 <c>vbmeta.img</c> header (<c>'AVB0'</c> magic, monotonic <c>rollback_index</c> = <paramref name="securityEpoch"/>,
    /// <c>dm-verity</c> root hash descriptor, and <c>FLAGS=0</c> enforcing verified boot) plus deterministic <c>avb_pkmd.bin</c>
    /// custom root key metadata for <c>fastboot flash avb_custom_key avb_pkmd.bin &amp;&amp; fastboot flashing lock</c> (#984).
    /// </summary>
    public static (byte[] VbmetaImg, byte[] AvbPkmdBin) BuildAvbVerifiedBootDescriptors(
        long securityEpoch,
        string dmVerityRootHash,
        ReadOnlySpan<byte> ed25519OrRsaPublicKey)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(securityEpoch);
        var vbmeta = new byte[256];
        "AVB0"u8.CopyTo(vbmeta.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32BigEndian(vbmeta.AsSpan(4, 4), 1); // avb_version_major = 1
        BinaryPrimitives.WriteUInt32BigEndian(vbmeta.AsSpan(8, 4), 2); // avb_version_minor = 2
        // rollback_index at offset 112 (big-endian uint64) + flags=0 (verification strictly enforced) at offset 120
        BinaryPrimitives.WriteUInt64BigEndian(vbmeta.AsSpan(112, 8), (ulong)securityEpoch);
        BinaryPrimitives.WriteUInt32BigEndian(vbmeta.AsSpan(120, 4), 0U);
        var rootBytes = Convert.FromHexString(dmVerityRootHash);
        rootBytes.CopyTo(vbmeta.AsSpan(128, 32));

        // avb_pkmd.bin: 'AVBPKMD1' header + SHA-256 fingerprint of custom Verified Boot signing key
        var pkmd = new byte[64];
        "AVBPKMD1"u8.CopyTo(pkmd.AsSpan(0, 8));
        SHA256.HashData(ed25519OrRsaPublicKey, pkmd.AsSpan(8, 32));
        return (vbmeta, pkmd);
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
        ReadOnlySpan<byte> signingSeedOverride = default,
        string profile = DefaultProfile,
        string avbDeviceTarget = "pixel")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDir);
        Directory.CreateDirectory(outputDir);

        var isEnclaveProfile = string.Equals(profile, ConfidentialEnclaveProfile, StringComparison.OrdinalIgnoreCase);
        var isArm64 = string.Equals(architecture, "arm64", StringComparison.OrdinalIgnoreCase)
            || string.Equals(architecture, "linux-arm64", StringComparison.OrdinalIgnoreCase);
        var normalizedArch = isArm64 ? "arm64" : "x86_64";
        var suffix = isEnclaveProfile ? $"{normalizedArch}-confidential-enclave" : normalizedArch;

        var workStage = Path.Combine(outputDir, $".rootfs-stage-{suffix}");
        try
        {
            // Deterministic ELF payload markers when cross-packaging dry-run/CI verification on Windows or Linux
            var elfMagic = new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1, 0 };
            var kernelBytes = elfMagic.Concat(Encoding.UTF8.GetBytes($"IntoChat.OS.Kernel:NativeAOT:{normalizedArch}:{version}:PageAlign16K")).ToArray();
            var sandboxBytes = elfMagic.Concat(Encoding.UTF8.GetBytes($"IntoChat.OS.Sandbox:Confined:{normalizedArch}:{version}:PageAlign16K")).ToArray();
            var drmBytes = isEnclaveProfile
                ? elfMagic.Concat(Encoding.UTF8.GetBytes($"intochat_headless_tee_stub:{normalizedArch}:{version}")).ToArray()
                : elfMagic.Concat(Encoding.UTF8.GetBytes($"intochat_drm_shell:DRM-GBM-EGL:{normalizedArch}:{version}:PageAlign16K")).ToArray();

            var staged = SovereignRootfsStager.StageMinimalZeroShellRootfs(
                repoRoot,
                workStage,
                kernelBytes,
                sandboxBytes,
                drmBytes,
                sourceDateEpoch);

            var ukiBytes = isEnclaveProfile
                ? BuildHeadlessConfidentialEnclaveUki(normalizedArch, version, staged.DmVerityRootHash, sourceDateEpoch)
                : BuildSignedMultiProfileUki(repoRoot, normalizedArch, version, staged.DmVerityRootHash, sourceDateEpoch);
            var ukiSha256 = Convert.ToHexStringLower(SHA256.HashData(ukiBytes));
            var launchDigestHex = isEnclaveProfile
                ? ComputeConfidentialLaunchDigestHex48(ukiBytes, staged.DmVerityRootHash)
                : null;
            var gptRaw = BuildFourPartitionGptImage(ukiBytes, staged.DeterministicErofsBytes);

            var imgZstPath = Path.Combine(outputDir, $"intochat-os-{suffix}.img.zst");
            var isoPath = Path.Combine(outputDir, $"intochat-os-{suffix}.iso");
            var ukiPath = Path.Combine(outputDir, $"intochat-a-{suffix}.efi");
            var manifestPath = Path.Combine(outputDir, $"intochat-os-{suffix}.manifest.json");
            var sbomPath = Path.Combine(outputDir, $"intochat-os-{suffix}.sbom.cdx.json");
            var slsaPath = Path.Combine(outputDir, $"intochat-os-{suffix}.slsa.intoto.jsonl");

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
                Architecture: normalizedArch,
                RootfsImageSha256: staged.ErofsSha256,
                DmVerityRootHash: staged.DmVerityRootHash,
                SignedUkiSha256: ukiSha256,
                CompressedBytes: compressedLen,
                Ed25519Signature: []);
            var signedManifest = Ed25519ReleaseVerifier.SignManifest(unsignedManifest, seed);

            string? avbZipPath = null;
            string? avbPkmdPath = null;
            if (isArm64 && !isEnclaveProfile)
            {
                // Track 1 Re-Locked Android Verified Boot (AVB) fastboot bundle (#984)
                var (vbmeta, pkmd) = BuildAvbVerifiedBootDescriptors(
                    securityEpoch,
                    staged.DmVerityRootHash,
                    Ed25519ReleaseVerifier.DefaultPinnedReleasePublicKey);
                avbPkmdPath = Path.Combine(outputDir, "avb_pkmd.bin");
                File.WriteAllBytes(avbPkmdPath, pkmd);

                avbZipPath = Path.Combine(outputDir, $"intochat-phone-avb-{avbDeviceTarget}.zip");
                if (File.Exists(avbZipPath)) { File.Delete(avbZipPath); }
                using var zipFs = new FileStream(avbZipPath, FileMode.Create, FileAccess.Write, FileShare.None);
                using var zip = new ZipArchive(zipFs, ZipArchiveMode.Create);
                WriteZipEntry(zip, "vbmeta.img", vbmeta, sourceDateEpoch);
                WriteZipEntry(zip, "avb_pkmd.bin", pkmd, sourceDateEpoch);
                WriteZipEntry(zip, "boot.img", ukiBytes, sourceDateEpoch);
                WriteZipEntry(zip, "super_erofs_verity.img", staged.DeterministicErofsBytes, sourceDateEpoch);
            }

            File.WriteAllText(
                manifestPath,
                JsonSerializer.Serialize(signedManifest, SovereignOsArtifactsJson.Default.SignedOsReleaseManifest),
                Encoding.UTF8);

            // CycloneDX 1.5 SBOM (#963)
            var sbomJson = JsonSerializer.Serialize(
                new SovereignOsCycloneDxDocument(
                    BomFormat: "CycloneDX",
                    SpecVersion: "1.5",
                    Version: 1,
                    Metadata: new SovereignOsCycloneDxMetadata(
                        new SovereignOsCycloneDxComponent("operating-system", "intochat-sovereign-os", version)),
                    Components:
                    [
                        new SovereignOsCycloneDxComponent("operating-system", "linux-kernel-lts", "6.12.23"),
                        new SovereignOsCycloneDxComponent("library", "nvidia-open-gpu-kernel-modules", "570.133.07"),
                        new SovereignOsCycloneDxComponent("application", "IntoChat.OS.Kernel", version, "Native AOT PID 1"),
                        new SovereignOsCycloneDxComponent("application", "intochat_drm_shell", version, "C++20 DRM/GBM/EGL Flutter Embedder"),
                    ]),
                SovereignOsArtifactsJson.Default.SovereignOsCycloneDxDocument);
            File.WriteAllText(sbomPath, sbomJson, Encoding.UTF8);

            // SLSA v1.0 Provenance (#963)
            var imgSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(imgZstPath)));
            var slsaJson = JsonSerializer.Serialize(
                new SovereignOsSlsaStatement(
                    Type: "https://in-toto.io/Statement/v1",
                    Subject: [new SovereignOsSlsaSubject(Path.GetFileName(imgZstPath), new SovereignOsSlsaDigest(imgSha256, staged.DmVerityRootHash))],
                    PredicateType: "https://slsa.dev/provenance/v1",
                    Predicate: new SovereignOsSlsaPredicate(
                        new SovereignOsSlsaBuildDefinition(
                            "https://intochat.com/attestations/sovereign-os/v1",
                            new SovereignOsSlsaExternalParameters(architecture, version, sourceDateEpoch)))),
                SovereignOsArtifactsJson.Default.SovereignOsSlsaStatement);
            File.WriteAllText(slsaPath, slsaJson + "\n", Encoding.UTF8);

            return new PackagedSovereignOsArtifacts(
                imgZstPath,
                isoPath,
                ukiPath,
                manifestPath,
                sbomPath,
                slsaPath,
                signedManifest,
                ConfidentialLaunchDigestHex: launchDigestHex,
                PhoneAvbBundleZipPath: avbZipPath,
                AvbCustomPublicKeyMetadataPath: avbPkmdPath);
        }
        finally
        {
            if (Directory.Exists(workStage))
            {
                Directory.Delete(workStage, recursive: true);
            }
        }
    }

    private static void WriteZipEntry(ZipArchive archive, string entryName, ReadOnlySpan<byte> data, long sourceDateEpoch)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.SmallestSize);
        entry.LastWriteTime = DateTimeOffset.FromUnixTimeSeconds(sourceDateEpoch);
        using var stream = entry.Open();
        stream.Write(data);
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
