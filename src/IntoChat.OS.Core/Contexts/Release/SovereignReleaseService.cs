using IntoChat.OS.Contracts.Release;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Release.Distribution;
using IntoChat.OS.Release.Virtualization;

namespace IntoChat.OS.Release;

// Owns release packaging, the QEMU/ISO gates and device provisioning on top of the ports in this folder.
// The Aspire AppHost pipeline/command adapters and the intochat.cs launcher call this service; nothing else
// in AppHost performs packaging or VM actuation directly.
public sealed class SovereignReleaseService : ISovereignRelease
{
    public Task<string[]> AssertPackagingInputsAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(OsBundleStage.AssertInputs(options.RepoRoot, options.Platform, options.SkipFlutter));
    }

    public Task<OsBundleLayout> StageOsBundleAsync(DistributionOptions options, CancellationToken cancellationToken = default)
        => OsBundleStage.StageAsync(options, cancellationToken);

    public Task PackDesktopAsync(DistributionOptions options, CancellationToken cancellationToken = default)
        => ClientDistributionPackager.PackDesktopAsync(options, cancellationToken);

    public Task PackMobileAsync(DistributionOptions options, CancellationToken cancellationToken = default)
        => ClientDistributionPackager.PackMobileAsync(options, cancellationToken);

    public Task<PackagedSovereignOsArtifacts> PackageOsAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var arch = options.Platform == ClientPlatform.SovereignArm64 ? "arm64" : "x86_64";
        cancellationToken.ThrowIfCancellationRequested();
        var artifacts = SovereignOsImagePackager.PackageDeterministicOsRelease(
            options.RepoRoot,
            options.ResolveOutputDir(),
            architecture: arch,
            version: options.Stamp.Version,
            profile: options.Profile ?? SovereignOsImagePackager.DefaultProfile);
        WriteReleaseManifestIfRequested(options);
        return Task.FromResult(artifacts);
    }

    // Emits the frozen ReleaseManifest contract next to the OS image when the caller supplied the image coordinates
    // (the cloud release pipeline reads .version/.osImage/.sandboxImage/.devBoxImage from release-manifest.json).
    private static void WriteReleaseManifestIfRequested(DistributionOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.OsImage)
            || string.IsNullOrWhiteSpace(options.SandboxImage)
            || string.IsNullOrWhiteSpace(options.DevBoxImage))
        {
            return;
        }

        var manifest = new ReleaseManifest(
            Version: options.Stamp.Version,
            OsImage: options.OsImage.Trim(),
            SandboxImage: options.SandboxImage.Trim(),
            DevBoxImage: options.DevBoxImage.Trim(),
            Commit: options.Commit,
            DevSlotImage: options.DevSlotImage ?? options.DevBoxImage.Trim(),
            Channel: options.Stamp.Channel,
            ProducedAt: DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        File.WriteAllText(options.ResolveReleaseManifestPath(), manifest.ToJson() + Environment.NewLine);
    }

    public Task<PackageOsResult> PackageOsAsync(string repoRoot, string outputDir, string architecture, string version, string profile = SovereignOsImagePackager.DefaultProfile, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var artifacts = SovereignOsImagePackager.PackageDeterministicOsRelease(
            repoRoot, outputDir, architecture, version, profile: profile);
        return Task.FromResult(new PackageOsResult(artifacts, architecture, version, profile));
    }

    public Task<SovereignBootAssertionReport> VerifyOsIsoGateAsync(string repoRoot, CancellationToken cancellationToken = default)
        => VerifyOsIsoGate.RunHeadlessGateAsync(repoRoot, ct: cancellationToken);

    public Task<TwoVmNatMeshVerificationReport> VerifyMeshAsync(string repoRoot, CancellationToken cancellationToken = default)
        => TwoVmNatMeshHarness.RunVerificationAsync(repoRoot, cancellationToken);

    public Task<QemuVmSpec> PrepareBootVmAsync(string repoRoot, SovereignBootMode mode, string architecture, string? gpuPassthroughBdf, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        cancellationToken.ThrowIfCancellationRequested();
        var arch = NormalizeArchitecture(architecture);
        var outDir = Path.Combine(repoRoot, "artifacts", "release");
        var isoPath = Path.Combine(outDir, $"intochat-os-{arch}.iso");
        if (!File.Exists(isoPath))
        {
            _ = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, outDir, arch, "1.0.0");
        }

        var spec = new QemuVmSpec(
            OsImagePath: isoPath,
            InternalNvmeQcow2Path: null,
            OvmfCodePath: DefaultOvmfCodePath(arch),
            EnrolledOvmfVarsPath: Path.Combine(outDir, $"UEFI_VARS.{arch}.enrolled.fd"),
            SwtpmStateDirectory: Path.Combine(outDir, "swtpm"),
            Headless: false,
            BootMode: mode,
            VfioGpuPassthroughBdf: gpuPassthroughBdf,
            Architecture: arch);
        return Task.FromResult(spec);
    }

    public IReadOnlyList<string> PreviewBootVmArguments(QemuVmSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var qemuBin = QemuMotherboardRunner.ResolveQemuBinary(spec.Architecture);
        var qemuArgs = QemuMotherboardRunner.BuildQemuArguments(spec, Path.Combine(spec.SwtpmStateDirectory, "swtpm.sock"));
        var preview = new List<string>(qemuArgs.Count + 1) { qemuBin };
        preview.AddRange(qemuArgs);
        return preview;
    }

    public async Task<int> PublishPortableUsbAsync(string usbDriveRoot, string repositoryRoot, CancellationToken cancellationToken = default)
    {
        var osDir = Path.Combine(usbDriveRoot, "bin", "os");
        Directory.CreateDirectory(osDir);
        var request = new HostProcessRequest("dotnet", [
            "publish",
            Path.Combine(repositoryRoot, "src", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel.csproj"),
            "-c", "Release",
            "-r", "win-x64",
            "-p:IntoChatOSAot=true",
            "-o", osDir,
        ])
        { WorkingDirectory = repositoryRoot, InheritConsole = true, CreateNoWindow = false };
        var result = await HostProcess.RunAsync(request, cancellationToken).ConfigureAwait(false);
        return result.ExitCode;
    }

    public static string NormalizeArchitecture(string architecture)
        => architecture.Contains("arm64", StringComparison.OrdinalIgnoreCase)
            || architecture.Contains("aarch64", StringComparison.OrdinalIgnoreCase)
            ? "arm64"
            : "x86_64";

    public static string DefaultOvmfCodePath(string architecture)
        => NormalizeArchitecture(architecture) == "arm64"
            ? "/usr/share/AAVMF/AAVMF_CODE.secboot.fd"
            : "/usr/share/OVMF/OVMF_CODE_4M.secboot.fd";
}
