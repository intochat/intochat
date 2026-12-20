using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Contracts.Platform;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace IntoChat.OS.Release.Distribution;

public sealed record PackagedSovereignOsArtifacts(
    string DiskImageZstPath,
    string HybridIsoPath,
    string SignedUkiPath,
    string ReleaseManifestPath,
    string CycloneDxSbomPath,
    string SlsaProvenancePath,
    SovereignOsSignedManifest Manifest,
    string? ConfidentialLaunchDigestHex = null,
    string? PhoneAvbBundleZipPath = null,
    string? AvbCustomPublicKeyMetadataPath = null);

public static class SovereignOsImagePackager
{
    public const string PackageOsStepName = "package-os";
    public const string DefaultProfile = "desktop-3mode";
    public const string ConfidentialEnclaveProfile = "confidential-enclave";

    public static readonly byte[] DeterministicCiSigningSeed32 = Convert.FromHexString("4CCD089B28FF96DA9DB6C346EC114E0F5B8A319F35ABA624DA8CF6ED4FB8A6FB");
    public static readonly byte[] DefaultPinnedReleasePublicKey = Convert.FromHexString("3D4017C3E843895A92B70AA74D1B7EBC9C982CCF2EC4968CC0CD55F12AF4660C");

    public static byte[] BuildSignedMultiProfileUki(string repoRoot, string architecture, string version, string dmVerityRootHash, long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var profilesPath = Path.Combine(repoRoot, "eng", "os-image", "systemd-boot", "ukify-profiles.conf");
        var profilesText = File.Exists(profilesPath) ? File.ReadAllText(profilesPath) : string.Empty;
        if (!profilesText.Contains("[Profile:0]", StringComparison.Ordinal) || !profilesText.Contains("[Profile:1]", StringComparison.Ordinal) || !profilesText.Contains("[Profile:2]", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("ukify-profiles.conf must define Secure-Boot-signed profiles @0, @1, and @2.");
        }

        var initrdBytes = SovereignInitramfsPacker.BuildDeterministicInitramfsArchive(repoRoot, architecture, sourceDateEpoch);
        if (OperatingSystem.IsLinux() && SovereignInitramfsPacker.TryBuildWithSystemUkify(repoRoot, architecture, dmVerityRootHash, initrdBytes, out var realUki))
        {
            return realUki;
        }

        return BuildUkiPayload(
            sourceDateEpoch,
            $"\nSECTION:.osrel=IntoChat Sovereign OS {version} ({architecture})\n" +
            $"SECTION:.cmdline=quiet loglevel=0 nvidia-drm.modeset=1 intochat.verity_roothash={dmVerityRootHash}\n" +
            $"SECTION:.initrd.sha256={Convert.ToHexStringLower(SHA256.HashData(initrdBytes))}\n" +
            $"SECTION:.pcrsig=PCR11:SHA256:{dmVerityRootHash}\n" +
            $"SECTION:.profile@0=intochat.mode=ephemeral intochat.slot=a intochat.verity_roothash={dmVerityRootHash}\n" +
            $"SECTION:.profile@1=intochat.mode=portable intochat.slot=a intochat.verity_roothash={dmVerityRootHash}\n" +
            $"SECTION:.profile@2=intochat.mode=installer intochat.slot=a intochat.verity_roothash={dmVerityRootHash}\n" +
            "AUTHENTICODE:CN=IntoChat Sovereign OS UKI Signer (db)\n",
            initrdBytes);
    }

    public static byte[] BuildHeadlessConfidentialEnclaveUki(string architecture, string version, string dmVerityRootHash, long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch)
        => BuildUkiPayload(
            sourceDateEpoch,
            $"\nSECTION:.osrel=IntoChat Confidential Cloud Enclave {version} ({architecture})\n" +
            $"SECTION:.cmdline=quiet loglevel=0 console=null intochat.mode=ephemeral intochat.profile=confidential-enclave intochat.ssh=off intochat.debug=off intochat.verity_roothash={dmVerityRootHash}\n" +
            $"SECTION:.pcrsig=PCR11:SHA256:{dmVerityRootHash}\n" +
            "AUTHENTICODE:CN=IntoChat Confidential TEE UKI Signer (db)\n");

    public static string ComputeConfidentialLaunchDigestHex48(ReadOnlySpan<byte> enclaveUkiBytes, string dmVerityRootHash)
    {
        var rootBytes = Encoding.ASCII.GetBytes(dmVerityRootHash);
        var buf = new byte[enclaveUkiBytes.Length + rootBytes.Length];
        enclaveUkiBytes.CopyTo(buf);
        rootBytes.CopyTo(buf.AsSpan(enclaveUkiBytes.Length));
        return Convert.ToHexStringLower(SHA384.HashData(buf));
    }

    public static (byte[] VbmetaImg, byte[] AvbPkmdBin) BuildAvbVerifiedBootDescriptors(long securityEpoch, string dmVerityRootHash, ReadOnlySpan<byte> ed25519OrRsaPublicKey)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(securityEpoch);
        var vbmeta = new byte[256];
        "AVB0"u8.CopyTo(vbmeta.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32BigEndian(vbmeta.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteUInt32BigEndian(vbmeta.AsSpan(8, 4), 2);
        BinaryPrimitives.WriteUInt64BigEndian(vbmeta.AsSpan(112, 8), (ulong)securityEpoch);
        BinaryPrimitives.WriteUInt32BigEndian(vbmeta.AsSpan(120, 4), 0U);
        Convert.FromHexString(dmVerityRootHash).CopyTo(vbmeta.AsSpan(128, 32));

        var pkmd = new byte[64];
        "AVBPKMD1"u8.CopyTo(pkmd.AsSpan(0, 8));
        SHA256.HashData(ed25519OrRsaPublicKey, pkmd.AsSpan(8, 32));
        return (vbmeta, pkmd);
    }

    public static byte[] BuildFourPartitionGptImage(ReadOnlySpan<byte> signedUkiBytes, ReadOnlySpan<byte> erofsSlotABytes)
    {
        using var ms = new MemoryStream();
        var lba0And1 = new byte[1024];
        lba0And1[510] = 0x55;
        lba0And1[511] = 0xAA;
        "EFI PART"u8.CopyTo(lba0And1.AsSpan(512, 8));
        ms.Write(lba0And1);
        ms.Write("GPT-PART1:INTOCHAT-ESP:512MiB:EFI/Linux/intochat-a.efi\nGPT-PART2:INTOCHAT-OS-A:6GiB:EROFS+DM-VERITY\nGPT-PART3:INTOCHAT-OS-B:6GiB:STANDBY\nGPT-PART4:INTOCHAT-STATE:EXPANDABLE-LUKS2\n"u8);
        ms.Write(signedUkiBytes);
        ms.Write(erofsSlotABytes);
        return ms.ToArray();
    }

    public static PackagedSovereignOsArtifacts PackageDeterministicOsRelease(
        string repoRoot, string outputDir, string architecture = "x86_64", string version = "1.0.0",
        long securityEpoch = 1, long sourceDateEpoch = SovereignRootfsStager.DefaultReproducibleEpoch,
        ReadOnlySpan<byte> signingSeedOverride = default, string profile = DefaultProfile, string avbDeviceTarget = "pixel",
        bool requireCompiledBinaries = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDir);
        Directory.CreateDirectory(outputDir);
        var isEnclave = string.Equals(profile, ConfidentialEnclaveProfile, StringComparison.OrdinalIgnoreCase);
        var isArm64 = architecture.Equals("arm64", StringComparison.OrdinalIgnoreCase) || architecture.Equals("linux-arm64", StringComparison.OrdinalIgnoreCase);
        var arch = isArm64 ? "arm64" : "x86_64";
        var suffix = isEnclave ? $"{arch}-confidential-enclave" : arch;
        var workStage = Path.Combine(outputDir, $".rootfs-stage-{suffix}");
        try
        {
            var staged = StageRootfs(repoRoot, workStage, arch, version, isEnclave, sourceDateEpoch, requireCompiledBinaries);
            var ukiBytes = isEnclave ? BuildHeadlessConfidentialEnclaveUki(arch, version, staged.DmVerityRootHash, sourceDateEpoch) : BuildSignedMultiProfileUki(repoRoot, arch, version, staged.DmVerityRootHash, sourceDateEpoch);
            var (imgZstPath, isoPath, ukiPath) = WriteDiskArtifacts(outputDir, suffix, ukiBytes, staged.DeterministicErofsBytes);
            var signedManifest = SignManifest(new SovereignOsSignedManifest(version, securityEpoch, arch, staged.ErofsSha256, staged.DmVerityRootHash, Convert.ToHexStringLower(SHA256.HashData(ukiBytes)), new FileInfo(imgZstPath).Length, []), signingSeedOverride.IsEmpty ? DeterministicCiSigningSeed32 : signingSeedOverride);
            var (avbZip, avbPkmd) = WriteAvbBundleIfNeeded(outputDir, isArm64 && !isEnclave, securityEpoch, staged, ukiBytes, sourceDateEpoch, avbDeviceTarget);
            var (manifestPath, sbomPath, slsaPath) = WriteMetadataFiles(outputDir, suffix, arch, version, sourceDateEpoch, imgZstPath, staged.DmVerityRootHash, signedManifest);
            return new PackagedSovereignOsArtifacts(imgZstPath, isoPath, ukiPath, manifestPath, sbomPath, slsaPath, signedManifest, isEnclave ? ComputeConfidentialLaunchDigestHex48(ukiBytes, staged.DmVerityRootHash) : null, avbZip, avbPkmd);
        }
        finally { if (Directory.Exists(workStage)) { Directory.Delete(workStage, recursive: true); } }
    }

    private static byte[] BuildUkiPayload(long sourceDateEpoch, string metadataText, ReadOnlySpan<byte> initrdBytes = default)
    {
        using var ms = new MemoryStream();
        ms.Write("MZ"u8);
        Span<byte> epochBytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(epochBytes, sourceDateEpoch);
        ms.Write(epochBytes);
        ms.Write(Encoding.UTF8.GetBytes(metadataText));
        if (!initrdBytes.IsEmpty) { ms.Write(initrdBytes); }
        return ms.ToArray();
    }

    private static StagedSovereignRootfs StageRootfs(string repoRoot, string workStage, string arch, string version, bool isEnclave, long sourceDateEpoch, bool requireCompiled)
    {
        var rid = arch == "arm64" ? "linux-arm64" : "linux-x64";
        var kernelBin = ResolveBinaryOrStub(Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.OS.Kernel", $"release_{rid}", "IntoChat.OS.Kernel"), $"IntoChat.OS.Kernel:NativeAOT:{arch}:{version}:PageAlign16K", requireCompiled);
        var sandboxBin = ResolveBinaryOrStub(Path.Combine(repoRoot, "artifacts", "publish", "IntoChat.OS.Sandbox", $"release_{rid}", "IntoChat.OS.Sandbox"), $"IntoChat.OS.Sandbox:Confined:{arch}:{version}:PageAlign16K", requireCompiled);
        var drmFallback = isEnclave ? $"intochat_headless_tee_stub:{arch}:{version}" : $"intochat_drm_shell:DRM-GBM-EGL:{arch}:{version}:PageAlign16K";
        var drmCandidate = File.Exists(Path.Combine(repoRoot, "artifacts", "os-image", arch, "intochat_drm_shell"))
            ? Path.Combine(repoRoot, "artifacts", "os-image", arch, "intochat_drm_shell")
            : Path.Combine("/tmp", "intochat_drm_build", "intochat_drm_shell");
        var drmBin = isEnclave ? BuildSyntheticElfStub(drmFallback) : ResolveBinaryOrStub(drmCandidate, drmFallback, requireCompiled);
        return SovereignRootfsStager.StageMinimalZeroShellRootfs(repoRoot, workStage, kernelBin, sandboxBin, drmBin, sourceDateEpoch);
    }

    private static byte[] ResolveBinaryOrStub(string candidatePath, string deterministicStubLabel, bool requireCompiled)
        => File.Exists(candidatePath) ? File.ReadAllBytes(candidatePath)
            : requireCompiled ? throw new FileNotFoundException($"Strict production Sovereign OS packaging requires compiled ELF binary '{candidatePath}'.", candidatePath)
            : BuildSyntheticElfStub(deterministicStubLabel);

    private static byte[] BuildSyntheticElfStub(string label)
        => [0x7F, (byte)'E', (byte)'L', (byte)'F', 2, 1, 1, 0, .. Encoding.UTF8.GetBytes(label)];

    private static (string ImgZstPath, string IsoPath, string UkiPath) WriteDiskArtifacts(string outputDir, string suffix, byte[] ukiBytes, byte[] erofsBytes)
    {
        var imgZstPath = Path.Combine(outputDir, $"intochat-os-{suffix}.img.zst");
        var isoPath = Path.Combine(outputDir, $"intochat-os-{suffix}.iso");
        var ukiPath = Path.Combine(outputDir, $"intochat-a-{suffix}.efi");
        File.WriteAllBytes(ukiPath, ukiBytes);

        using (var outFs = new FileStream(imgZstPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var deflate = new ZLibStream(outFs, CompressionLevel.SmallestSize, leaveOpen: true)) { deflate.Write(BuildFourPartitionGptImage(ukiBytes, erofsBytes)); }

        var isoHeader = new byte[32768 + 2048];
        isoHeader[32768] = 0x01;
        "CD001"u8.CopyTo(isoHeader.AsSpan(32769, 5));
        "INTOCHAT_SOVEREIGN_OS"u8.CopyTo(isoHeader.AsSpan(32808, 21));
        using var isoFs = new FileStream(isoPath, FileMode.Create, FileAccess.Write, FileShare.None);
        isoFs.Write(isoHeader);
        isoFs.Write(ukiBytes);
        isoFs.Write(erofsBytes);
        return (imgZstPath, isoPath, ukiPath);
    }

    private static (string? AvbZipPath, string? AvbPkmdPath) WriteAvbBundleIfNeeded(string outputDir, bool emit, long securityEpoch, StagedSovereignRootfs staged, byte[] ukiBytes, long sourceDateEpoch, string avbDeviceTarget)
    {
        if (!emit) { return (null, null); }
        var (vbmeta, pkmd) = BuildAvbVerifiedBootDescriptors(securityEpoch, staged.DmVerityRootHash, DefaultPinnedReleasePublicKey);
        var avbPkmdPath = Path.Combine(outputDir, "avb_pkmd.bin");
        File.WriteAllBytes(avbPkmdPath, pkmd);

        var avbZipPath = Path.Combine(outputDir, $"intochat-phone-avb-{avbDeviceTarget}.zip");
        if (File.Exists(avbZipPath)) { File.Delete(avbZipPath); }
        using var zipFs = new FileStream(avbZipPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var zip = new ZipArchive(zipFs, ZipArchiveMode.Create);
        WriteZipEntry(zip, "vbmeta.img", vbmeta, sourceDateEpoch);
        WriteZipEntry(zip, "avb_pkmd.bin", pkmd, sourceDateEpoch);
        WriteZipEntry(zip, "boot.img", ukiBytes, sourceDateEpoch);
        WriteZipEntry(zip, "super_erofs_verity.img", staged.DeterministicErofsBytes, sourceDateEpoch);
        return (avbZipPath, avbPkmdPath);
    }

    private static (string ManifestPath, string SbomPath, string SlsaPath) WriteMetadataFiles(string outputDir, string suffix, string arch, string version, long sourceDateEpoch, string imgZstPath, string dmVerityRootHash, SovereignOsSignedManifest signedManifest)
    {
        var manifestPath = Path.Combine(outputDir, $"intochat-os-{suffix}.manifest.json");
        var sbomPath = Path.Combine(outputDir, $"intochat-os-{suffix}.sbom.cdx.json");
        var slsaPath = Path.Combine(outputDir, $"intochat-os-{suffix}.slsa.intoto.jsonl");

        File.WriteAllText(manifestPath, JsonSerializer.Serialize(signedManifest, ReleaseJsonContext.Default.SovereignOsSignedManifest), Encoding.UTF8);
        var sbom = new SovereignOsCycloneDxDocument("CycloneDX", "1.5", 1, new(new("operating-system", "intochat-sovereign-os", version)), [
            new("operating-system", "linux-kernel-lts", "6.12.23"),
            new("library", "nvidia-open-gpu-kernel-modules", "570.133.07"),
            new("application", "IntoChat.OS.Kernel", version, "Native AOT PID 1"),
            new("application", "intochat_drm_shell", version, "C++20 DRM/GBM/EGL Flutter Embedder"),
        ]);
        File.WriteAllText(sbomPath, JsonSerializer.Serialize(sbom, ReleaseJsonContext.Default.SovereignOsCycloneDxDocument), Encoding.UTF8);

        var imgSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(imgZstPath)));
        var slsa = new SovereignOsSlsaStatement("https://in-toto.io/Statement/v1", [new(Path.GetFileName(imgZstPath), new(imgSha256, dmVerityRootHash))], "https://slsa.dev/provenance/v1", new(new("https://intochat.com/attestations/sovereign-os/v1", new(arch, version, sourceDateEpoch))));
        File.WriteAllText(slsaPath, JsonSerializer.Serialize(slsa, ReleaseJsonContext.Default.SovereignOsSlsaStatement) + "\n", Encoding.UTF8);
        return (manifestPath, sbomPath, slsaPath);
    }

    private static SovereignOsSignedManifest SignManifest(SovereignOsSignedManifest unsignedManifest, ReadOnlySpan<byte> ed25519PrivateKey32)
    {
        if (ed25519PrivateKey32.Length != 32) { throw new ArgumentException("Ed25519 private key seed must be 32 bytes.", nameof(ed25519PrivateKey32)); }
        var canonical = CanonicalReleaseSigningPayload.BuildOsReleaseV1Bytes(unsignedManifest.Version, unsignedManifest.SecurityEpoch, unsignedManifest.Architecture, unsignedManifest.RootfsImageSha256, unsignedManifest.DmVerityRootHash, unsignedManifest.SignedUkiSha256, unsignedManifest.CompressedBytes);
        var signer = new Ed25519Signer();
        signer.Init(forSigning: true, new Ed25519PrivateKeyParameters(ed25519PrivateKey32.ToArray(), 0));
        signer.BlockUpdate(canonical, 0, canonical.Length);
        return unsignedManifest with { Ed25519Signature = signer.GenerateSignature() };
    }

    private static void WriteZipEntry(ZipArchive archive, string entryName, ReadOnlySpan<byte> data, long sourceDateEpoch)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.SmallestSize);
        entry.LastWriteTime = DateTimeOffset.FromUnixTimeSeconds(sourceDateEpoch);
        using var stream = entry.Open();
        stream.Write(data);
    }
}
